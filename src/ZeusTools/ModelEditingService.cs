using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Runtime.CompilerServices;
using System.Text;
using System.Web.Script.Serialization;

namespace ZeusTweaker
{
    public sealed class ModelValidationCapability
    {
        public string Id { get; private set; }
        public string Difficulty { get; private set; }
        public string Section { get; private set; }
        public string ObjectName { get; private set; }
        public string Field { get; private set; }
        public int ColumnIndex { get; private set; }
        public int OccurrenceIndex { get; private set; }
        public string StableAddress { get; private set; }
        public string ModelRelativePath { get; private set; }
        public string BaselineModelSha256 { get; private set; }
        public int BaselineValue { get; private set; }
        public int VerifiedValue { get; private set; }
        public ReadOnlyCollection<int> VerifiedValues { get; private set; }
        public bool HasGeneralBounds { get; private set; }
        public int MinimumValue { get; private set; }
        public int MaximumValue { get; private set; }
        public string Evidence { get; private set; }
        public string Observation { get; private set; }
        public bool TrialAvailable { get; private set; }
        public string CandidateInputConstraint { get; private set; }
        public int CandidateMinimumValue { get; private set; }
        public int CandidateMaximumValue { get; private set; }

        internal ModelValidationCapability(Dictionary<string, object> value)
        {
            Id = ReadString(value, "id");
            Difficulty = ReadString(value, "difficulty");
            Section = ReadString(value, "section");
            ObjectName = ReadString(value, "object");
            Field = ReadString(value, "field");
            ColumnIndex = value.ContainsKey("column_index")
                ? ReadInt(value, "column_index")
                : 3;
            OccurrenceIndex = value.ContainsKey("occurrence_index")
                ? ReadInt(value, "occurrence_index")
                : 0;
            ModelRelativePath = ReadString(value, "model_file");
            BaselineModelSha256 = ReadString(value, "baseline_model_sha256");
            BaselineValue = ReadInt(value, "baseline_value");
            object[] verifiedValues = value["verified_values"] as object[];
            if (verifiedValues == null || verifiedValues.Length == 0)
            {
                throw new InvalidDataException("Model 能力记录必须包含至少一个明确验证值。");
            }
            List<int> parsedVerifiedValues = new List<int>();
            HashSet<int> uniqueVerifiedValues = new HashSet<int>();
            foreach (object item in verifiedValues)
            {
                int parsed = Convert.ToInt32(item, CultureInfo.InvariantCulture);
                if (!uniqueVerifiedValues.Add(parsed)) throw new InvalidDataException("Model 能力清单包含重复验证值。");
                parsedVerifiedValues.Add(parsed);
            }
            VerifiedValues = new ReadOnlyCollection<int>(parsedVerifiedValues);
            VerifiedValue = parsedVerifiedValues[0];
            HasGeneralBounds = value.ContainsKey("general_lower_or_upper_bound_verified") &&
                Convert.ToBoolean(value["general_lower_or_upper_bound_verified"], CultureInfo.InvariantCulture);
            MinimumValue = value.ContainsKey("minimum_value") ? ReadInt(value, "minimum_value") : Int32.MinValue;
            MaximumValue = value.ContainsKey("maximum_value") ? ReadInt(value, "maximum_value") : Int32.MaxValue;
            Evidence = ReadString(value, "evidence");
            Observation = ReadString(value, "observation");
            TrialAvailable = false;
            CandidateInputConstraint = String.Empty;
            CandidateMinimumValue = Int32.MinValue;
            CandidateMaximumValue = Int32.MaxValue;
            if (String.IsNullOrEmpty(Id) || String.IsNullOrEmpty(ModelRelativePath) ||
                String.IsNullOrEmpty(BaselineModelSha256) || String.IsNullOrEmpty(ObjectName) ||
                String.IsNullOrEmpty(Field) || String.IsNullOrEmpty(Difficulty) ||
                ColumnIndex < 2 || OccurrenceIndex < 0)
            {
                throw new InvalidDataException("Model 能力记录缺少必要字段。");
            }
            StableAddress = ModelRelativePath + "|" + Difficulty + "|" + Section + "|" + ObjectName + "#" +
                OccurrenceIndex.ToString(CultureInfo.InvariantCulture) + "|" + Field + "@" +
                ColumnIndex.ToString(CultureInfo.InvariantCulture);
            if (HasGeneralBounds && (!value.ContainsKey("minimum_value") || !value.ContainsKey("maximum_value") || MinimumValue > MaximumValue))
            {
                throw new InvalidDataException("已验证范围能力必须提供有效的最小值和最大值。");
            }
            if (!HasGeneralBounds && (value.ContainsKey("minimum_value") || value.ContainsKey("maximum_value")))
            {
                throw new InvalidDataException("未验证通用范围的能力不能携带可写入边界。");
            }
        }

        private ModelValidationCapability(ModelValidationCapability source, bool trialAvailable)
        {
            Id = source.Id;
            Difficulty = source.Difficulty;
            Section = source.Section;
            ObjectName = source.ObjectName;
            Field = source.Field;
            ColumnIndex = source.ColumnIndex;
            OccurrenceIndex = source.OccurrenceIndex;
            StableAddress = source.StableAddress;
            ModelRelativePath = source.ModelRelativePath;
            BaselineModelSha256 = source.BaselineModelSha256;
            BaselineValue = source.BaselineValue;
            VerifiedValue = source.VerifiedValue;
            VerifiedValues = source.VerifiedValues;
            HasGeneralBounds = source.HasGeneralBounds;
            MinimumValue = source.MinimumValue;
            MaximumValue = source.MaximumValue;
            Evidence = source.Evidence;
            Observation = source.Observation;
            TrialAvailable = trialAvailable;
            CandidateInputConstraint = trialAvailable ? ModelTrialCapabilityCatalog.SignedIntegerConstraint : String.Empty;
            CandidateMinimumValue = trialAvailable ? Int32.MinValue : Int32.MaxValue;
            CandidateMaximumValue = trialAvailable ? Int32.MaxValue : Int32.MinValue;
        }

        private ModelValidationCapability(ModelTrialCapability trial)
        {
            Id = trial.CapabilityId;
            Difficulty = trial.Entry.Difficulty;
            Section = trial.Entry.Section;
            ObjectName = trial.Entry.ObjectName;
            Field = trial.Entry.Field;
            ColumnIndex = trial.Entry.ColumnIndex;
            OccurrenceIndex = trial.Entry.OccurrenceIndex;
            StableAddress = trial.StableAddress;
            ModelRelativePath = trial.Entry.ModelRelativePath;
            BaselineModelSha256 = trial.Entry.BaselineFileSha256;
            BaselineValue = trial.BaselineValue;
            VerifiedValue = 0;
            VerifiedValues = new ReadOnlyCollection<int>(new List<int>());
            HasGeneralBounds = false;
            MinimumValue = Int32.MinValue;
            MaximumValue = Int32.MaxValue;
            Evidence = String.Empty;
            Observation = String.Empty;
            TrialAvailable = true;
            CandidateInputConstraint = trial.CandidateInputConstraint;
            CandidateMinimumValue = trial.MinimumValue;
            CandidateMaximumValue = trial.MaximumValue;
        }

        internal ModelValidationCapability WithTrialAvailability()
        {
            return TrialAvailable ? this : new ModelValidationCapability(this, true);
        }

        internal static ModelValidationCapability CreateTrial(ModelTrialCapability trial)
        {
            if (trial == null) throw new ArgumentNullException("trial");
            return new ModelValidationCapability(trial);
        }

        public bool IsValueVerified(int candidate)
        {
            return HasGeneralBounds
                ? candidate >= MinimumValue && candidate <= MaximumValue
                : VerifiedValues.Contains(candidate);
        }

        public bool IsValueAllowed(int candidate)
        {
            return candidate == BaselineValue || IsValueVerified(candidate) || TrialAvailable;
        }

        public static ModelValidationCapability CreateForTesting(string id, string difficulty, string section,
            string objectName, string field, string modelRelativePath, string baselineModelSha256,
            int baselineValue, int verifiedValue)
        {
            return CreateForTesting(id, difficulty, section, objectName, field, modelRelativePath,
                baselineModelSha256, baselineValue, verifiedValue, 3, 0);
        }

        public static ModelValidationCapability CreateForTesting(string id, string difficulty, string section,
            string objectName, string field, string modelRelativePath, string baselineModelSha256,
            int baselineValue, int verifiedValue, int columnIndex, int occurrenceIndex)
        {
            return CreateForTestingWithVerifiedValues(id, difficulty, section, objectName, field,
                modelRelativePath, baselineModelSha256, baselineValue, new int[] { verifiedValue }, columnIndex, occurrenceIndex);
        }

        public static ModelValidationCapability CreateForTestingWithVerifiedValues(string id, string difficulty, string section,
            string objectName, string field, string modelRelativePath, string baselineModelSha256,
            int baselineValue, int[] verifiedValues, int columnIndex, int occurrenceIndex)
        {
            Dictionary<string, object> value = new Dictionary<string, object>();
            value["id"] = id;
            value["difficulty"] = difficulty;
            value["section"] = section;
            value["object"] = objectName;
            value["field"] = field;
            value["column_index"] = columnIndex;
            value["occurrence_index"] = occurrenceIndex;
            value["model_file"] = modelRelativePath;
            value["baseline_model_sha256"] = baselineModelSha256;
            value["baseline_value"] = baselineValue;
            List<object> boxedVerifiedValues = new List<object>();
            foreach (int verifiedValue in verifiedValues) boxedVerifiedValues.Add(verifiedValue);
            value["verified_values"] = boxedVerifiedValues.ToArray();
            value["general_lower_or_upper_bound_verified"] = false;
            value["evidence"] = "test fixture";
            value["observation"] = "test fixture";
            return new ModelValidationCapability(value);
        }

        public static ModelValidationCapability CreateForTestingWithRange(string id, string difficulty, string section,
            string objectName, string field, string modelRelativePath, string baselineModelSha256,
            int baselineValue, int minimumValue, int maximumValue, int columnIndex, int occurrenceIndex)
        {
            if (minimumValue > maximumValue) throw new ArgumentException("最小值不能大于最大值。");
            Dictionary<string, object> value = new Dictionary<string, object>();
            value["id"] = id;
            value["difficulty"] = difficulty;
            value["section"] = section;
            value["object"] = objectName;
            value["field"] = field;
            value["column_index"] = columnIndex;
            value["occurrence_index"] = occurrenceIndex;
            value["model_file"] = modelRelativePath;
            value["baseline_model_sha256"] = baselineModelSha256;
            value["baseline_value"] = baselineValue;
            value["verified_values"] = minimumValue == maximumValue
                ? new object[] { minimumValue }
                : new object[] { minimumValue, maximumValue };
            value["general_lower_or_upper_bound_verified"] = true;
            value["minimum_value"] = minimumValue;
            value["maximum_value"] = maximumValue;
            value["evidence"] = "test fixture";
            value["observation"] = "test fixture";
            return new ModelValidationCapability(value);
        }

        private static string ReadString(Dictionary<string, object> dictionary, string name)
        {
            object value;
            return dictionary.TryGetValue(name, out value) ? Convert.ToString(value, CultureInfo.InvariantCulture) : String.Empty;
        }

        private static int ReadInt(Dictionary<string, object> dictionary, string name)
        {
            object value;
            if (!dictionary.TryGetValue(name, out value))
            {
                throw new InvalidDataException("Model 能力记录缺少数值：" + name);
            }
            return Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }
    }

    public sealed class ModelPresetCombinationEvidence
    {
        public string PresetId { get; private set; }
        public ReadOnlyDictionary<string, int> TargetValues { get; private set; }
        public string Evidence { get; private set; }
        public string Observation { get; private set; }

        internal ModelPresetCombinationEvidence(string presetId, IDictionary<string, int> targetValues,
            string evidence, string observation)
        {
            PresetId = presetId;
            TargetValues = new ReadOnlyDictionary<string, int>(new Dictionary<string, int>(targetValues, StringComparer.Ordinal));
            Evidence = evidence;
            Observation = observation;
        }

        internal bool Matches(string presetId, IDictionary<string, int> targetValues)
        {
            if (!String.Equals(PresetId, presetId, StringComparison.Ordinal) || TargetValues.Count != targetValues.Count)
                return false;
            foreach (KeyValuePair<string, int> pair in targetValues)
            {
                int expected;
                if (!TargetValues.TryGetValue(pair.Key, out expected) || expected != pair.Value) return false;
            }
            return true;
        }
    }

    public sealed class ModelPresetTargetEvidence
    {
        public string PresetId { get; private set; }
        public string CapabilityId { get; private set; }
        public int Value { get; private set; }
        public string Evidence { get; private set; }
        public string Observation { get; private set; }

        internal ModelPresetTargetEvidence(string presetId, string capabilityId, int value,
            string evidence, string observation)
        {
            PresetId = presetId;
            CapabilityId = capabilityId;
            Value = value;
            Evidence = evidence;
            Observation = observation;
        }

        internal static ModelPresetTargetEvidence CreateForTesting(string presetId,
            ModelValidationCapability capability, int value)
        {
            return new ModelPresetTargetEvidence(presetId, capability.Id, value,
                "test fixture target evidence", "test fixture observed enhancement");
        }
    }

    public sealed class ModelCapabilityCatalog
    {
        public string GameEdition { get; private set; }
        public string GameExecutableSha256 { get; private set; }
        public ModelValidationCapability Capability { get; private set; }
        public ReadOnlyCollection<ModelValidationCapability> Capabilities { get; private set; }
        public ReadOnlyCollection<ModelPresetCombinationEvidence> PresetCombinationEvidence { get; private set; }
        public ReadOnlyCollection<ModelPresetTargetEvidence> PresetTargetEvidence { get; private set; }
        public bool RequiresSchemaValidation { get; private set; }
        private readonly Dictionary<string, ModelValidationCapability> capabilitiesById;
        private readonly Dictionary<string, ModelValidationCapability> capabilitiesByAddress;
        private readonly Dictionary<string, ModelPresetTargetEvidence> presetTargetsByKey;

        private ModelCapabilityCatalog(string edition, string executableSha256, IList<ModelValidationCapability> capabilities,
            IList<ModelPresetCombinationEvidence> presetCombinationEvidence,
            IList<ModelPresetTargetEvidence> presetTargetEvidence, bool requiresSchemaValidation)
        {
            GameEdition = edition;
            GameExecutableSha256 = executableSha256;
            RequiresSchemaValidation = requiresSchemaValidation;
            if (capabilities == null || capabilities.Count == 0) throw new InvalidDataException("Model 能力清单必须至少包含一项已验证能力。");
            List<ModelValidationCapability> copy = new List<ModelValidationCapability>(capabilities);
            capabilitiesById = new Dictionary<string, ModelValidationCapability>(StringComparer.Ordinal);
            capabilitiesByAddress = new Dictionary<string, ModelValidationCapability>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> baselineByFile = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> addresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (ModelValidationCapability capability in copy)
            {
                if (capability == null || capabilitiesById.ContainsKey(capability.Id))
                    throw new InvalidDataException("Model 能力清单包含空记录或重复 ID。");
                string baseline;
                if (baselineByFile.TryGetValue(capability.ModelRelativePath, out baseline) &&
                    !String.Equals(baseline, capability.BaselineModelSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("同一 Model 文件的能力记录声明了不同基准指纹。");
                baselineByFile[capability.ModelRelativePath] = capability.BaselineModelSha256;
                if (!addresses.Add(capability.StableAddress))
                    throw new InvalidDataException("Model 能力清单重复声明同一字段地址：" + capability.StableAddress);
                capabilitiesById.Add(capability.Id, capability);
                capabilitiesByAddress.Add(capability.StableAddress, capability);
            }
            Capabilities = new ReadOnlyCollection<ModelValidationCapability>(copy);
            Capability = copy[0];
            PresetCombinationEvidence = new ReadOnlyCollection<ModelPresetCombinationEvidence>(
                presetCombinationEvidence == null ? new List<ModelPresetCombinationEvidence>() :
                    new List<ModelPresetCombinationEvidence>(presetCombinationEvidence));
            List<ModelPresetTargetEvidence> targetCopy = presetTargetEvidence == null
                ? new List<ModelPresetTargetEvidence>() : new List<ModelPresetTargetEvidence>(presetTargetEvidence);
            presetTargetsByKey = new Dictionary<string, ModelPresetTargetEvidence>(StringComparer.Ordinal);
            foreach (ModelPresetTargetEvidence evidence in targetCopy)
            {
                if (evidence == null || !capabilitiesById.ContainsKey(evidence.CapabilityId) ||
                    presetTargetsByKey.ContainsKey(PresetTargetKey(evidence.PresetId, evidence.CapabilityId)))
                    throw new InvalidDataException("人物预设目标证据包含空项、未知能力或重复字段。");
                ModelValidationCapability capability = capabilitiesById[evidence.CapabilityId];
                if (evidence.Value == capability.BaselineValue || !capability.IsValueVerified(evidence.Value) ||
                    String.IsNullOrWhiteSpace(evidence.Evidence) || String.IsNullOrWhiteSpace(evidence.Observation))
                    throw new InvalidDataException("人物预设目标值必须是非原版且有证据的已验证值：" + capability.StableAddress);
                if (!FigureTargetGroupCatalog.IsCombatPreset(evidence.PresetId))
                    throw new InvalidDataException("未支持的人物属性预设目标证据：" + evidence.PresetId);
                if (!IsFigurePresetField(evidence.PresetId, capability))
                    throw new InvalidDataException("人物预设目标证据指向不匹配的字段：" + capability.StableAddress);
                presetTargetsByKey.Add(PresetTargetKey(evidence.PresetId, evidence.CapabilityId), evidence);
            }
            PresetTargetEvidence = new ReadOnlyCollection<ModelPresetTargetEvidence>(targetCopy);
        }

        public ModelValidationCapability Find(string id)
        {
            ModelValidationCapability capability;
            if (String.IsNullOrEmpty(id) || !capabilitiesById.TryGetValue(id, out capability))
                throw new KeyNotFoundException("能力清单中没有 Model 字段能力：" + id);
            return capability;
        }

        internal ModelValidationCapability FindByStableAddress(string stableAddress)
        {
            ModelValidationCapability capability;
            return !String.IsNullOrEmpty(stableAddress) &&
                capabilitiesByAddress.TryGetValue(stableAddress, out capability) ? capability : null;
        }

        internal ModelCapabilityCatalog WithTrialCapabilities(ModelTrialCapabilityCatalog trialCatalog)
        {
            if (trialCatalog == null) throw new ArgumentNullException("trialCatalog");
            List<ModelValidationCapability> union = new List<ModelValidationCapability>(Capabilities);
            Dictionary<string, int> indexesByAddress = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < union.Count; i++)
            {
                indexesByAddress.Add(union[i].StableAddress, i);
                ids.Add(union[i].Id);
            }
            foreach (ModelTrialCapability trial in trialCatalog.Capabilities)
            {
                int existingIndex;
                if (indexesByAddress.TryGetValue(trial.StableAddress, out existingIndex))
                {
                    union[existingIndex] = union[existingIndex].WithTrialAvailability();
                }
                else
                {
                    ModelValidationCapability generated = ModelValidationCapability.CreateTrial(trial);
                    if (!ids.Add(generated.Id))
                        throw new InvalidDataException("Model 试用能力 ID 与现有能力冲突：" + generated.Id);
                    indexesByAddress.Add(generated.StableAddress, union.Count);
                    union.Add(generated);
                }
            }
            return new ModelCapabilityCatalog(GameEdition, GameExecutableSha256, union,
                PresetCombinationEvidence, PresetTargetEvidence, RequiresSchemaValidation);
        }

        public bool HasValidatedPresetCombination(string presetId, IDictionary<string, int> targetValues)
        {
            return PresetCombinationEvidence.Any(item => item.Matches(presetId, targetValues));
        }

        public bool TryGetValidatedPresetTarget(string presetId, string capabilityId, out int value)
        {
            ModelPresetTargetEvidence evidence;
            if (presetTargetsByKey.TryGetValue(PresetTargetKey(presetId, capabilityId), out evidence))
            {
                value = evidence.Value;
                return true;
            }
            value = 0;
            return false;
        }

        private static string PresetTargetKey(string presetId, string capabilityId)
        {
            return (presetId ?? String.Empty) + "|" + (capabilityId ?? String.Empty);
        }

        private static bool IsFigurePresetField(string presetId, ModelValidationCapability capability)
        {
            string section = capability.Section.ToUpperInvariant();
            string field = capability.Field.ToUpperInvariant();
            if (section != "ALL FIGURES" && section != "ALL ENEMIES") return false;
            switch (presetId)
            {
                case "figure-high-health": return field == "HITPOINTS";
                case "figure-high-attack": return field == "ATTACK" || field == "MISSILEATTACK";
                case "figure-high-defense": return field == "ARMOR" || field == "MISSILEARMOR";
                case "figure-high-speed":
                case "figure-service-speed": return field == "SPEED";
                case "figure-high-missile-rate": return field == "MISSILERATE";
                default: return false;
            }
        }

        internal static ModelPresetCombinationEvidence CreateCombinationForTesting(string presetId,
            IDictionary<string, int> targetValues)
        {
            return new ModelPresetCombinationEvidence(presetId, targetValues, "test fixture combination evidence",
                "test fixture combination observation");
        }

        public static ModelCapabilityCatalog Load(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("缺少 T02 生成的 Model 能力清单。", path);
            }
            return LoadJson(File.ReadAllText(path, Encoding.UTF8));
        }

        internal static ModelCapabilityCatalog LoadEmbedded()
        {
            return LoadJson(EmbeddedApplicationData.ReadText(EmbeddedApplicationData.ModelCapabilitiesResource));
        }

        private static ModelCapabilityCatalog LoadJson(string json)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            Dictionary<string, object> root = serializer.DeserializeObject(json) as Dictionary<string, object>;
            if (root == null || ReadInt(root, "schema_version") != 1)
            {
                throw new InvalidDataException("Model 能力清单格式或版本不受支持。");
            }
            Dictionary<string, object> identity = root["game_identity"] as Dictionary<string, object>;
            object[] values = root["capabilities"] as object[];
            if (identity == null || values == null || values.Length == 0)
            {
                throw new InvalidDataException("Model 能力清单必须明确包含一个目标版本和至少一项已验证能力。");
            }
            string edition = ReadString(identity, "edition");
            string executableSha256 = ReadString(identity, "executable_sha256");
            if (String.IsNullOrEmpty(edition) || !IsSha256(executableSha256))
            {
                throw new InvalidDataException("Model 能力清单缺少可执行文件身份指纹。");
            }
            List<ModelValidationCapability> capabilities = new List<ModelValidationCapability>();
            foreach (object item in values)
            {
                Dictionary<string, object> capability = item as Dictionary<string, object>;
                if (capability == null) throw new InvalidDataException("Model 能力清单记录格式无效。");
                capabilities.Add(new ModelValidationCapability(capability));
            }
            Dictionary<string, ModelValidationCapability> capabilitiesById = capabilities.ToDictionary(item => item.Id, StringComparer.Ordinal);
            List<ModelPresetTargetEvidence> targetEvidence = new List<ModelPresetTargetEvidence>();
            object targetRoot;
            if (root.TryGetValue("validated_preset_targets", out targetRoot))
            {
                object[] targetValues = targetRoot as object[];
                if (targetValues == null) throw new InvalidDataException("人物预设目标验证记录必须是数组。");
                foreach (object targetObject in targetValues)
                {
                    Dictionary<string, object> target = targetObject as Dictionary<string, object>;
                    if (target == null) throw new InvalidDataException("人物预设目标验证记录格式无效。");
                    string presetId = ReadString(target, "preset_id");
                    string capabilityId = ReadString(target, "capability_id");
                    ModelValidationCapability capability;
                    if (!FigureTargetGroupCatalog.IsCombatPreset(presetId) || !capabilitiesById.TryGetValue(capabilityId, out capability))
                        throw new InvalidDataException("人物预设目标记录引用未知预设或字段能力。");
                    int value = ReadInt(target, "value");
                    if (value == capability.BaselineValue || !capability.IsValueVerified(value))
                        throw new InvalidDataException("人物预设目标必须是非原版且已验证的值：" + capability.StableAddress);
                    string evidence = ReadString(target, "evidence");
                    string observation = ReadString(target, "observation");
                    if (String.IsNullOrWhiteSpace(evidence) || String.IsNullOrWhiteSpace(observation))
                        throw new InvalidDataException("人物预设目标必须注明测试证据和观察结果。");
                    targetEvidence.Add(new ModelPresetTargetEvidence(presetId, capabilityId, value, evidence, observation));
                }
            }
            List<ModelPresetCombinationEvidence> combinationEvidence = new List<ModelPresetCombinationEvidence>();
            object[] combinationValues;
            object combinationRoot;
            if (root.TryGetValue("validated_preset_combinations", out combinationRoot))
            {
                combinationValues = combinationRoot as object[];
                if (combinationValues == null) throw new InvalidDataException("预设组合验证记录必须是数组。");
                foreach (object combinationValue in combinationValues)
                {
                    Dictionary<string, object> combination = combinationValue as Dictionary<string, object>;
                    if (combination == null) throw new InvalidDataException("预设组合验证记录格式无效。");
                    string presetId = ReadString(combination, "preset_id");
                    if (presetId != "high-attraction" && presetId != "negative-attraction-off" && presetId != "housing-crime-off" &&
                        presetId != "figure-high-attack" && presetId != "figure-high-defense")
                        throw new InvalidDataException("该预设不支持组合级验证记录：" + presetId);
                    object[] combinationTargets = combination["targets"] as object[];
                    if (combinationTargets == null || combinationTargets.Length < 2)
                        throw new InvalidDataException("多字段预设组合必须至少列出两个目标字段。");
                    Dictionary<string, int> targetMap = new Dictionary<string, int>(StringComparer.Ordinal);
                    foreach (object targetValue in combinationTargets)
                    {
                        Dictionary<string, object> target = targetValue as Dictionary<string, object>;
                        if (target == null) throw new InvalidDataException("组合验证目标格式无效。");
                        string capabilityId = ReadString(target, "capability_id");
                        ModelValidationCapability capability;
                        if (!capabilitiesById.TryGetValue(capabilityId, out capability))
                            throw new InvalidDataException("组合验证目标引用了未登记的字段能力：" + capabilityId);
                        int value = ReadInt(target, "value");
                        if (value != capability.BaselineValue && !capability.IsValueVerified(value))
                            throw new InvalidDataException("组合验证目标超出字段已验证值/范围：" + capability.StableAddress);
                        if (targetMap.ContainsKey(capabilityId))
                            throw new InvalidDataException("组合验证记录重复声明字段能力：" + capabilityId);
                        targetMap.Add(capabilityId, value);
                        if (presetId == "figure-high-attack" || presetId == "figure-high-defense")
                        {
                            ModelPresetTargetEvidence matchingTarget = targetEvidence.FirstOrDefault(item =>
                                item.PresetId == presetId && item.CapabilityId == capabilityId && item.Value == value);
                            if (matchingTarget == null)
                                throw new InvalidDataException("人物多字段预设组合缺少相同值的字段目标实测记录：" + capability.StableAddress);
                        }
                    }
                    string evidence = ReadString(combination, "evidence");
                    string observation = ReadString(combination, "observation");
                    if (String.IsNullOrWhiteSpace(evidence) || String.IsNullOrWhiteSpace(observation))
                        throw new InvalidDataException("组合验证记录必须包含证据来源和观察结果。");
                    combinationEvidence.Add(new ModelPresetCombinationEvidence(presetId, targetMap, evidence, observation));
                }
            }
            return new ModelCapabilityCatalog(edition, executableSha256.ToLowerInvariant(), capabilities,
                combinationEvidence, targetEvidence, true);
        }

        public static ModelCapabilityCatalog CreateForTesting(string executableSha256, ModelValidationCapability capability)
        {
            return CreateForTesting(executableSha256, new ModelValidationCapability[] { capability });
        }

        public static ModelCapabilityCatalog CreateForTesting(string executableSha256, ModelValidationCapability[] capabilities)
        {
            return CreateForTesting(executableSha256, capabilities, new ModelPresetCombinationEvidence[0]);
        }

        internal static ModelCapabilityCatalog CreateForTesting(string executableSha256,
            ModelValidationCapability[] capabilities, ModelPresetCombinationEvidence[] combinationEvidence)
        {
            return new ModelCapabilityCatalog("test fixture", executableSha256.ToLowerInvariant(), capabilities,
                combinationEvidence, new ModelPresetTargetEvidence[0], false);
        }

        internal static ModelCapabilityCatalog CreateForTesting(string executableSha256,
            ModelValidationCapability[] capabilities, ModelPresetCombinationEvidence[] combinationEvidence,
            ModelPresetTargetEvidence[] targetEvidence)
        {
            return new ModelCapabilityCatalog("test fixture", executableSha256.ToLowerInvariant(), capabilities,
                combinationEvidence, targetEvidence, false);
        }

        private static string ReadString(Dictionary<string, object> dictionary, string name)
        {
            object value;
            return dictionary.TryGetValue(name, out value) ? Convert.ToString(value, CultureInfo.InvariantCulture) : String.Empty;
        }

        private static int ReadInt(Dictionary<string, object> dictionary, string name)
        {
            object value;
            if (!dictionary.TryGetValue(name, out value))
            {
                throw new InvalidDataException("Model 能力清单缺少字段：" + name);
            }
            return Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }

        private static bool IsSha256(string value)
        {
            if (String.IsNullOrEmpty(value) || value.Length != 64)
            {
                return false;
            }
            for (int i = 0; i < value.Length; i++)
            {
                if (!Uri.IsHexDigit(value[i]))
                {
                    return false;
                }
            }
            return true;
        }
    }

    public interface IModelFileOperations
    {
        bool FileExists(string path);
        byte[] ReadAllBytes(string path);
        void WriteAllBytes(string path, byte[] contents);
        void WriteAllText(string path, string contents);
        void CreateDirectory(string path);
        bool ReplaceContentsIfUnchanged(string targetPath, string expectedFingerprint, string stagedPath, byte[] recoveryContents);
        void DeleteFile(string path);
    }

    public sealed class PhysicalModelFileOperations : IModelFileOperations
    {
        private readonly Action<FileStream> beforeWriteHookForTesting;

        public PhysicalModelFileOperations() { }

        internal PhysicalModelFileOperations(Action<FileStream> beforeWriteHook)
        {
            beforeWriteHookForTesting = beforeWriteHook;
        }

        public bool FileExists(string path) { return File.Exists(path); }
        public byte[] ReadAllBytes(string path) { return File.ReadAllBytes(path); }
        public void WriteAllBytes(string path, byte[] contents) { File.WriteAllBytes(path, contents); }
        public void WriteAllText(string path, string contents) { File.WriteAllText(path, contents, new UTF8Encoding(false)); }
        public void CreateDirectory(string path) { Directory.CreateDirectory(path); }
        public bool ReplaceContentsIfUnchanged(string targetPath, string expectedFingerprint, string stagedPath, byte[] recoveryContents)
        {
            FileStream stream;
            try
            {
                // Exclusive sharing blocks both write handles and path replacement for the whole compare/write window.
                stream = new FileStream(targetPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }
            catch (Exception error)
            {
                throw new ModelFileCommitNotStartedException("无法独占锁定目标文件；未开始写入。", error);
            }
            using (stream)
            {
                string actual = ModelEditService.Sha256(stream);
                if (!String.Equals(actual, expectedFingerprint, StringComparison.OrdinalIgnoreCase)) return false;
                byte[] contents = File.ReadAllBytes(stagedPath);
                try
                {
                    WriteAndVerify(stream, contents, beforeWriteHookForTesting);
                }
                catch (Exception writeError)
                {
                    try
                    {
                        WriteAndVerify(stream, recoveryContents, beforeWriteHookForTesting);
                    }
                    catch (Exception recoveryError)
                    {
                        throw new IOException("目标文件写入失败，且独占锁内的即时恢复也失败。", new AggregateException(writeError, recoveryError));
                    }
                    throw new IOException("目标文件写入失败；已在独占锁内恢复原始字节。", writeError);
                }
                return true;
            }
        }

        private static void WriteAndVerify(FileStream stream, byte[] contents, Action<FileStream> beforeWriteHook)
        {
            stream.Position = 0;
            stream.SetLength(0);
            if (beforeWriteHook != null) beforeWriteHook(stream);
            stream.Write(contents, 0, contents.Length);
            stream.Flush(true);
            string written = ModelEditService.Sha256(stream);
            if (!String.Equals(written, ModelEditService.Sha256(contents), StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("独占写入后的目标文件指纹不符。");
            }
        }
        public void DeleteFile(string path) { File.Delete(path); }
    }

    internal sealed class ModelFileCommitNotStartedException : IOException
    {
        internal ModelFileCommitNotStartedException(string message, Exception innerException) : base(message, innerException) { }
    }

    public interface IGameProcessInspector
    {
        bool IsRunning(string executablePath);
    }

    public sealed class WindowsGameProcessInspector : IGameProcessInspector
    {
        public bool IsRunning(string executablePath)
        {
            string expected = Path.GetFullPath(executablePath);
            foreach (Process process in Process.GetProcessesByName("Zeus"))
            {
                try
                {
                    using (process)
                    {
                        string actual = Path.GetFullPath(process.MainModule.FileName);
                        if (String.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                }
                catch
                {
                    // If a Zeus process exists but its path cannot be inspected, fail closed.
                    return true;
                }
            }
            return false;
        }
    }

    public sealed class ModelEditSnapshot
    {
        public string FilePath { get; private set; }
        public string Fingerprint { get; private set; }
        public string Difficulty { get; private set; }
        public string ObjectName { get; private set; }
        public string Field { get; private set; }
        public int BaselineValue { get; private set; }
        public int CurrentValue { get; private set; }
        public int VerifiedValue { get; private set; }
        public ReadOnlyCollection<int> VerifiedValues { get; private set; }
        public bool HasGeneralBounds { get; private set; }
        public int MinimumValue { get; private set; }
        public int MaximumValue { get; private set; }
        public string VerifiedBoundary { get; private set; }
        public bool TrialAvailable { get; private set; }
        public string CandidateInputConstraint { get; private set; }

        internal ModelEditSnapshot(string path, string fingerprint, ModelValidationCapability capability, int currentValue)
        {
            FilePath = path;
            Fingerprint = fingerprint;
            Difficulty = capability.Difficulty;
            ObjectName = capability.ObjectName;
            Field = capability.Field;
            BaselineValue = capability.BaselineValue;
            CurrentValue = currentValue;
            VerifiedValue = capability.VerifiedValue;
            VerifiedValues = capability.VerifiedValues;
            HasGeneralBounds = capability.HasGeneralBounds;
            MinimumValue = capability.MinimumValue;
            MaximumValue = capability.MaximumValue;
            TrialAvailable = capability.TrialAvailable;
            CandidateInputConstraint = capability.CandidateInputConstraint;
            List<string> allowedValues = new List<string>();
            foreach (int value in capability.VerifiedValues) allowedValues.Add(value.ToString(CultureInfo.InvariantCulture));
            VerifiedBoundary = capability.HasGeneralBounds
                ? "已验证范围：" + capability.MinimumValue.ToString(CultureInfo.InvariantCulture) + "～" + capability.MaximumValue.ToString(CultureInfo.InvariantCulture)
                : allowedValues.Count == 0
                    ? "未实测"
                    : "已验证离散值：" + String.Join("、", allowedValues.ToArray()) + "；未验证通用上下界";
        }
    }

    public sealed class ModelEditPlan
    {
        public string Id { get; private set; }
        public string FilePath { get; private set; }
        public string InputFingerprint { get; private set; }
        public string OutputFingerprint { get; private set; }
        public int CurrentValue { get; private set; }
        public int ProposedValue { get; private set; }
        public string Preview { get; private set; }
        internal byte[] InputBytes { get; private set; }
        internal byte[] OutputBytes { get; private set; }

        internal ModelEditPlan(string filePath, byte[] inputBytes, byte[] outputBytes, string inputFingerprint,
            int currentValue, int proposedValue, ModelValidationCapability capability)
        {
            Id = Guid.NewGuid().ToString("N");
            FilePath = filePath;
            InputBytes = inputBytes;
            OutputBytes = outputBytes;
            InputFingerprint = inputFingerprint;
            OutputFingerprint = ModelEditService.Sha256(outputBytes);
            CurrentValue = currentValue;
            ProposedValue = proposedValue;
            Preview = capability.Difficulty + " / " + capability.ObjectName + " / " + capability.Field + ": " +
                currentValue.ToString(CultureInfo.InvariantCulture) + " → " + proposedValue.ToString(CultureInfo.InvariantCulture) +
                Environment.NewLine + "文件：" + filePath + Environment.NewLine +
                "输入 SHA-256：" + inputFingerprint + Environment.NewLine +
                "输出 SHA-256：" + OutputFingerprint;
        }
    }

    public sealed class ModelOperationResult
    {
        public bool Succeeded { get; private set; }
        public bool TargetMatchesExpectedState { get; private set; }
        public string Message { get; private set; }
        public string Fingerprint { get; private set; }

        internal ModelOperationResult(bool succeeded, bool targetMatchesExpectedState, string message, string fingerprint)
        {
            Succeeded = succeeded;
            TargetMatchesExpectedState = targetMatchesExpectedState;
            Message = message;
            Fingerprint = fingerprint;
        }
    }

    public sealed class ModelEditService
    {


        private readonly string targetDirectory;
        private readonly string executablePath;
        private readonly string modelPath;
        private readonly ModelCapabilityCatalog catalog;
        private readonly ModelValidationCapability capability;
        private readonly IModelFileOperations files;
        private readonly IGameProcessInspector gameProcesses;
        private readonly byte[] baselineBytes;
        private readonly HashSet<string> knownFingerprints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private ModelEditPlan pendingPlan;



        public ModelEditService(string targetDirectory, ModelCapabilityCatalog catalog)
            : this(targetDirectory, catalog, new PhysicalModelFileOperations(), new WindowsGameProcessInspector())
        {
        }

        public ModelEditService(string targetDirectory, ModelCapabilityCatalog catalog, IModelFileOperations files, IGameProcessInspector gameProcesses)
            : this(targetDirectory, catalog, catalog == null || catalog.Capability == null ? null : catalog.Capability.Id, files, gameProcesses)
        {
        }

        public ModelEditService(string targetDirectory, ModelCapabilityCatalog catalog, string capabilityId)
            : this(targetDirectory, catalog, capabilityId, new PhysicalModelFileOperations(), new WindowsGameProcessInspector())
        {
        }

        public ModelEditService(string targetDirectory, ModelCapabilityCatalog catalog, string capabilityId,
            IModelFileOperations files, IGameProcessInspector gameProcesses)
        {
            if (catalog == null || String.IsNullOrEmpty(capabilityId) || files == null || gameProcesses == null)
            {
                throw new ArgumentNullException("catalog");
            }
            this.targetDirectory = Path.GetFullPath(targetDirectory);
            this.catalog = catalog;
            capability = catalog.Find(capabilityId);
            this.files = files;
            this.gameProcesses = gameProcesses;
            executablePath = Path.Combine(this.targetDirectory, "Zeus.exe");
            modelPath = ResolveTargetPath(this.targetDirectory, capability.ModelRelativePath);
            if (!files.FileExists(executablePath) || !files.FileExists(modelPath))
            {
                throw new FileNotFoundException("目标缺少 Zeus.exe 或要求的 Model 文件。");
            }
            RequireExecutableIdentity();
            byte[] currentBytes = files.ReadAllBytes(modelPath);
            string currentFingerprint = Sha256(currentBytes);
            if (String.Equals(currentFingerprint, capability.BaselineModelSha256, StringComparison.OrdinalIgnoreCase))
            {
                baselineBytes = currentBytes;
            }
            else
            {
                List<KeyValuePair<ModelValidationCapability, int>> restoreValues =
                    new List<KeyValuePair<ModelValidationCapability, int>>();
                foreach (ModelValidationCapability fileCapability in catalog.Capabilities.Where(item =>
                    String.Equals(item.ModelRelativePath, capability.ModelRelativePath, StringComparison.OrdinalIgnoreCase)))
                {
                    int currentValue = ModelTextDocument.ReadInteger(currentBytes, fileCapability);
                    if (currentValue == fileCapability.BaselineValue) continue;
                    if (!fileCapability.IsValueAllowed(currentValue))
                        throw new InvalidDataException("Model 文件含有能力目录未登记的值；为避免覆盖未知修改，自定义编辑入口保持禁用：" +
                            fileCapability.StableAddress);
                    restoreValues.Add(new KeyValuePair<ModelValidationCapability, int>(
                        fileCapability, fileCapability.BaselineValue));
                }
                byte[] candidateBaseline = ModelTextDocument.ReplaceIntegers(currentBytes, restoreValues);
                if (!String.Equals(Sha256(candidateBaseline), capability.BaselineModelSha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("Model 文件不是已登记字段值的组合；仍有未映射差异，编辑入口保持禁用。");
                }
                baselineBytes = candidateBaseline;
                knownFingerprints.Add(currentFingerprint);
            }
            knownFingerprints.Add(capability.BaselineModelSha256);
        }

        public ModelEditSnapshot ReadCurrent()
        {
            RequireExecutableIdentity();
            byte[] contents = files.ReadAllBytes(modelPath);
            string fingerprint = Sha256(contents);
            RequireKnownFingerprint(fingerprint);
            int value = ModelTextDocument.ReadInteger(contents, capability);
            return new ModelEditSnapshot(modelPath, fingerprint, capability, value);
        }

        public ModelEditPlan CreatePlan(int proposedValue)
        {
            RequireExecutableIdentity();
            if (!capability.IsValueAllowed(proposedValue))
            {
                if (capability.TrialAvailable)
                    throw new InvalidOperationException("候选输入必须是 Int32 有符号整数；此格式约束不代表游戏稳定范围。");
                if (capability.HasGeneralBounds)
                {
                    throw new InvalidOperationException("当前只允许已验证范围 " +
                        capability.MinimumValue.ToString(CultureInfo.InvariantCulture) + "～" +
                        capability.MaximumValue.ToString(CultureInfo.InvariantCulture) + " 内的整数值。");
                }
                List<string> allowedValues = new List<string>();
                foreach (int value in capability.VerifiedValues) allowedValues.Add(value.ToString(CultureInfo.InvariantCulture));
                throw new InvalidOperationException("当前只开放经实测的离散值：" + String.Join("、", allowedValues.ToArray()) + "。");
            }
            byte[] input = files.ReadAllBytes(modelPath);
            string fingerprint = Sha256(input);
            RequireKnownFingerprint(fingerprint);
            int currentValue = ModelTextDocument.ReadInteger(input, capability);
            if (!capability.IsValueAllowed(currentValue))
            {
                throw new InvalidDataException("当前 CST 与已知基准或实测值不一致；没有生成变更计划。");
            }
            byte[] output = currentValue == proposedValue
                ? (byte[])input.Clone()
                : ModelTextDocument.ReplaceInteger(input, capability, proposedValue);
            pendingPlan = new ModelEditPlan(modelPath, input, output, fingerprint, currentValue, proposedValue, capability);
            return pendingPlan;
        }

        public void DiscardDraft()
        {
            pendingPlan = null;
        }

        public ModelOperationResult ApplyPendingPlan()
        {
            using (GameTransactionLock.Acquire(targetDirectory))
                return ApplyPendingPlanCore();
        }

        private ModelOperationResult ApplyPendingPlanCore()
        {
            if (pendingPlan == null)
            {
                throw new InvalidOperationException("请先生成预览。");
            }
            ModelEditPlan plan = pendingPlan;
            RequireExecutableIdentity();
            if (gameProcesses.IsRunning(executablePath))
            {
                return new ModelOperationResult(false, true, "目标游戏正在运行或进程路径无法核验；没有写入文件。", Sha256(files.ReadAllBytes(modelPath)));
            }
            string actualFingerprint = Sha256(files.ReadAllBytes(modelPath));
            if (!String.Equals(actualFingerprint, plan.InputFingerprint, StringComparison.OrdinalIgnoreCase))
            {
                pendingPlan = null;
                return new ModelOperationResult(false, false, "Model 文件在预览后发生变化；已丢弃过期计划，未写入文件。", actualFingerprint);
            }
            if (String.Equals(plan.InputFingerprint, plan.OutputFingerprint, StringComparison.OrdinalIgnoreCase))
            {
                pendingPlan = null;
                return new ModelOperationResult(true, true, "目标已是待应用值；没有文件差异。", actualFingerprint);
            }
            ModelOperationResult result = Commit(plan.InputBytes, plan.OutputBytes, plan.InputFingerprint, plan.OutputFingerprint, "apply");
            if (result.Succeeded)
            {
                knownFingerprints.Add(plan.OutputFingerprint);

                pendingPlan = null;
            }

            return result;
        }

        public ModelOperationResult ExportPendingPlan(string destinationFile)
        {
            if (pendingPlan == null)
            {
                throw new InvalidOperationException("请先生成预览。");
            }
            ModelEditPlan plan = pendingPlan;
            RequireExecutableIdentity();
            string actualFingerprint = Sha256(files.ReadAllBytes(modelPath));
            if (!String.Equals(actualFingerprint, plan.InputFingerprint, StringComparison.OrdinalIgnoreCase))
            {
                pendingPlan = null;
                return new ModelOperationResult(false, false, "Model 文件在预览后发生变化；已丢弃过期计划，未导出。", actualFingerprint);
            }
            string destination = Path.GetFullPath(destinationFile);
            if (IsWithinDirectory(destination, targetDirectory))
            {
                throw new InvalidOperationException("导出路径不能位于目标游戏目录中。");
            }
            string manifestPath = Path.Combine(Path.GetDirectoryName(destination), "ZeusTweaker-export-manifest.json");
            if (files.FileExists(destination) || files.FileExists(manifestPath))
            {
                throw new IOException("导出文件或适配清单已存在；请使用新的空目录或文件名。");
            }
            files.CreateDirectory(Path.GetDirectoryName(destination));
            files.WriteAllBytes(destination, plan.OutputBytes);
            if (!String.Equals(Sha256(files.ReadAllBytes(destination)), plan.OutputFingerprint, StringComparison.OrdinalIgnoreCase))
            {
                files.DeleteFile(destination);
                return new ModelOperationResult(false, true, "导出文件指纹校验失败；已删除不完整导出，游戏目标未改变。", actualFingerprint);
            }
            Dictionary<string, object> manifest = new Dictionary<string, object>();
            manifest["schema_version"] = 1;
            manifest["game_edition"] = catalog.GameEdition;
            manifest["game_executable_sha256"] = catalog.GameExecutableSha256;
            manifest["difficulty"] = capability.Difficulty;
            manifest["object"] = capability.ObjectName;
            manifest["field"] = capability.Field;
            manifest["baseline_value"] = capability.BaselineValue;
            manifest["exported_value"] = plan.ProposedValue;
            manifest["source_file"] = capability.ModelRelativePath;
            manifest["source_sha256"] = plan.InputFingerprint;
            manifest["exported_sha256"] = plan.OutputFingerprint;
            manifest["evidence"] = capability.Evidence;
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            try
            {
                files.WriteAllText(manifestPath, serializer.Serialize(manifest));
            }
            catch
            {
                files.DeleteFile(destination);
                if (files.FileExists(manifestPath)) files.DeleteFile(manifestPath);
                throw;
            }
            return new ModelOperationResult(true, true, "已导出修改后的 Model 文件与适配清单；源游戏目录未改变。", actualFingerprint);
        }

        public ModelOperationResult RestoreOriginal()
        {
            using (GameTransactionLock.Acquire(targetDirectory))
                return RestoreOriginalCore();
        }

        private ModelOperationResult RestoreOriginalCore()
        {
            DiscardDraft();
            RequireExecutableIdentity();
            if (gameProcesses.IsRunning(executablePath))
            {
                return new ModelOperationResult(false, true, "目标游戏正在运行或进程路径无法核验；没有恢复文件。", Sha256(files.ReadAllBytes(modelPath)));
            }
            byte[] current = files.ReadAllBytes(modelPath);
            string currentFingerprint = Sha256(current);
            RequireKnownFingerprint(currentFingerprint);
            string baselineFingerprint = capability.BaselineModelSha256;
            if (String.Equals(currentFingerprint, baselineFingerprint, StringComparison.OrdinalIgnoreCase))
            {
                return new ModelOperationResult(true, true, "文件已经是本次会话识别的 ENG 原版状态。", currentFingerprint);
            }
            ModelOperationResult result = Commit(current, baselineBytes, currentFingerprint, baselineFingerprint, "restore-original");
            if (result.Succeeded)
            {
                knownFingerprints.Add(baselineFingerprint);

            }

            return result;
        }

        private ModelOperationResult Commit(byte[] before, byte[] after, string beforeFingerprint, string afterFingerprint, string operation)
        {
            using (GameTransactionLock.Acquire(targetDirectory))
                return CommitUnderLock(before, after, beforeFingerprint, afterFingerprint, operation);
        }

        private ModelOperationResult CommitUnderLock(byte[] before, byte[] after, string beforeFingerprint,
            string afterFingerprint, string operation)
        {
            GameFileTransactionResult result = new GameFileTransaction(targetDirectory, files, gameProcesses)
                .ApplyAtomically(operation, new[] { new GameFileChangeSnapshot(capability.ModelRelativePath, before, after) });
            return new ModelOperationResult(result.Succeeded, result.TargetMatchesExpectedState,
                result.Message, ReadFingerprintOrUnknown());
        }

        private string ReadFingerprintOrUnknown()
        {
            try { return Sha256(files.ReadAllBytes(modelPath)); }
            catch { return null; }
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

        private void RequireKnownFingerprint(string fingerprint)
        {
            if (!knownFingerprints.Contains(fingerprint))
            {
                throw new InvalidDataException("Model 文件指纹不属于本次识别的基准或已知操作结果；拒绝覆盖外部变化。");
            }
        }

        private static bool IsSha256(string value)
        {
            if (String.IsNullOrEmpty(value) || value.Length != 64) return false;
            for (int i = 0; i < value.Length; i++) if (!Uri.IsHexDigit(value[i])) return false;
            return true;
        }

        private static string ResolveTargetPath(string root, string relativePath)
        {
            if (Path.IsPathRooted(relativePath))
            {
                throw new InvalidDataException("能力清单中的 Model 路径必须是相对路径。");
            }
            string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            if (!full.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("能力清单中的 Model 路径越出游戏目录。");
            }
            return full;
        }

        private static bool IsWithinDirectory(string path, string directory)
        {
            string root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(path);
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }

        public static string Sha256(byte[] contents)
        {
            using (SHA256 digest = SHA256.Create())
            {
                byte[] hash = digest.ComputeHash(contents);
                StringBuilder result = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) result.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return result.ToString();
            }
        }

        public static string Sha256(string path)
        {
            return Sha256(File.ReadAllBytes(path));
        }

        public static string Sha256(Stream stream)
        {
            if (stream.CanSeek) stream.Position = 0;
            using (SHA256 digest = SHA256.Create())
            {
                byte[] hash = digest.ComputeHash(stream);
                StringBuilder result = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) result.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return result.ToString();
            }
        }
    }

    internal static class ModelTextDocument
    {
        private sealed class TokenRange
        {
            internal readonly int Start;
            internal readonly int Length;
            internal TokenRange(int start, int length) { Start = start; Length = length; }
        }

        private sealed class RowRecord
        {
            internal readonly int LineStart;
            internal readonly int ContentEnd;
            internal readonly int FieldCount;
            internal readonly int[] Commas;
            internal readonly string Section;
            internal readonly bool SectionMarkersSeen;
            internal readonly string LabelName;
            internal readonly string RecordName;
            internal readonly string FigureName;

            internal RowRecord(int lineStart, int contentEnd, int[] commas, string section,
                bool sectionMarkersSeen, string labelName, string recordName, string figureName)
            {
                LineStart = lineStart;
                ContentEnd = contentEnd;
                Commas = commas;
                FieldCount = commas.Length + 1;
                Section = section;
                SectionMarkersSeen = sectionMarkersSeen;
                LabelName = labelName;
                RecordName = recordName;
                FigureName = figureName;
            }

            internal TokenRange GetToken(int columnIndex)
            {
                int start = columnIndex == 0 ? LineStart : Commas[columnIndex - 1] + 1;
                int end = columnIndex < Commas.Length ? Commas[columnIndex] : ContentEnd;
                return new TokenRange(start, end - start);
            }
        }

        private sealed class DocumentIndex
        {
            private readonly Dictionary<string, List<RowRecord>> rowsByObject =
                new Dictionary<string, List<RowRecord>>(StringComparer.Ordinal);

            internal DocumentIndex(byte[] contents)
            {
                string currentSection = String.Empty;
                bool sectionMarkersSeen = false;
                int lineStart = 0;
                while (lineStart < contents.Length)
                {
                    int lineEnd = lineStart;
                    while (lineEnd < contents.Length && contents[lineEnd] != 10) lineEnd++;
                    int contentEnd = lineEnd;
                    if (contentEnd > lineStart && contents[contentEnd - 1] == 13) contentEnd--;

                    List<int> commaPositions = new List<int>();
                    for (int offset = lineStart; offset < contentEnd; offset++)
                        if (contents[offset] == 44) commaPositions.Add(offset);
                    int[] commas = commaPositions.ToArray();
                    string upperLine = Encoding.ASCII.GetString(contents, lineStart, contentEnd - lineStart).ToUpperInvariant();
                    if (upperLine.Contains("ALL BUILDINGS"))
                    {
                        currentSection = "BUILDINGS";
                        sectionMarkersSeen = true;
                    }
                    else if (upperLine.Contains("ALL HOUSES"))
                    {
                        currentSection = "HOUSES";
                        sectionMarkersSeen = true;
                    }

                    int fieldCount = commas.Length + 1;
                    string field0 = GetTrimmedField(contents, lineStart, contentEnd, commas, 0, fieldCount);
                    string field1 = GetTrimmedField(contents, lineStart, contentEnd, commas, 1, fieldCount);
                    string field2 = GetTrimmedField(contents, lineStart, contentEnd, commas, 2, fieldCount);
                    string field3 = GetTrimmedField(contents, lineStart, contentEnd, commas, 3, fieldCount);
                    string labelName = fieldCount > 1 && field1 == "{" ? field0 : null;
                    string recordName = fieldCount > 2 && field2 == "{" ? field1 : null;
                    string figureName = fieldCount > 2 && (field2 == "{" || (fieldCount > 3 && field3 == "{"))
                        ? field1 : null;
                    if (!String.IsNullOrEmpty(labelName) || !String.IsNullOrEmpty(recordName) ||
                        !String.IsNullOrEmpty(figureName))
                    {
                        RowRecord row = new RowRecord(lineStart, contentEnd, commas, currentSection,
                            sectionMarkersSeen, labelName, recordName, figureName);
                        HashSet<string> keys = new HashSet<string>(StringComparer.Ordinal);
                        if (!String.IsNullOrEmpty(labelName)) keys.Add(labelName);
                        if (!String.IsNullOrEmpty(recordName)) keys.Add(recordName);
                        if (!String.IsNullOrEmpty(figureName)) keys.Add(figureName);
                        foreach (string key in keys)
                        {
                            List<RowRecord> rows;
                            if (!rowsByObject.TryGetValue(key, out rows))
                            {
                                rows = new List<RowRecord>();
                                rowsByObject.Add(key, rows);
                            }
                            rows.Add(row);
                        }
                    }
                    lineStart = lineEnd + 1;
                }
            }

            internal TokenRange Find(byte[] contents, string expectedSection, string objectName,
                int columnIndex, int occurrenceIndex)
            {
                if (contents == null) throw new ArgumentNullException("contents");
                if (String.IsNullOrEmpty(objectName) || columnIndex < 0 || occurrenceIndex < 0)
                    throw new InvalidDataException("Model 字段地址无效。");
                List<RowRecord> rows;
                int matches = 0;
                if (rowsByObject.TryGetValue(objectName, out rows))
                {
                    bool figureSection = String.Equals(expectedSection, "ALL FIGURES", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(expectedSection, "ALL ENEMIES", StringComparison.OrdinalIgnoreCase);
                    bool fixedLabelSection = String.Equals(expectedSection, "HOUSES", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(expectedSection, "TAX", StringComparison.OrdinalIgnoreCase);
                    foreach (RowRecord row in rows)
                    {
                        bool labelBasedRow = fixedLabelSection ||
                            (String.IsNullOrEmpty(expectedSection) && !String.IsNullOrEmpty(row.LabelName));
                        bool rowMatches = figureSection
                            ? String.Equals(row.FigureName, objectName, StringComparison.Ordinal)
                            : labelBasedRow
                                ? String.Equals(row.LabelName, objectName, StringComparison.Ordinal)
                                : String.Equals(row.RecordName, objectName, StringComparison.Ordinal);
                        if (!rowMatches || row.FieldCount <= columnIndex ||
                            (!String.IsNullOrEmpty(expectedSection) && row.SectionMarkersSeen &&
                             !String.Equals(row.Section, expectedSection, StringComparison.OrdinalIgnoreCase)))
                            continue;
                        if (matches++ == occurrenceIndex)
                        {
                            TokenRange token = row.GetToken(columnIndex);
                            if (token.Length <= 0) break;
                            return token;
                        }
                    }
                }
                throw new InvalidDataException("Model 对象或字段不存在：" + objectName + "（出现序号 " +
                    occurrenceIndex.ToString(CultureInfo.InvariantCulture) + "）");
            }

            private static string GetTrimmedField(byte[] contents, int lineStart, int contentEnd,
                int[] commas, int columnIndex, int fieldCount)
            {
                if (columnIndex >= fieldCount) return String.Empty;
                int start = columnIndex == 0 ? lineStart : commas[columnIndex - 1] + 1;
                int end = columnIndex < commas.Length ? commas[columnIndex] : contentEnd;
                return Encoding.ASCII.GetString(contents, start, end - start).Trim();
            }
        }

        private sealed class PendingReplacement
        {
            internal readonly TokenRange Token;
            internal readonly byte[] Bytes;
            internal PendingReplacement(TokenRange token, int value)
            {
                Token = token;
                Bytes = Encoding.ASCII.GetBytes(value.ToString(CultureInfo.InvariantCulture));
            }
        }

        private static readonly ConditionalWeakTable<byte[], DocumentIndex> indexes =
            new ConditionalWeakTable<byte[], DocumentIndex>();

        internal static string ReadText(byte[] contents, string section, string objectName,
            int columnIndex, int occurrenceIndex)
        {
            TokenRange token = FindToken(contents, section, objectName, columnIndex, occurrenceIndex);
            return Encoding.ASCII.GetString(contents, token.Start, token.Length);
        }

        internal static int ReadInteger(byte[] contents, ModelValidationCapability capability)
        {
            if (capability == null) throw new ArgumentNullException("capability");
            TokenRange token = FindToken(contents, capability.Section, capability.ObjectName,
                capability.ColumnIndex, capability.OccurrenceIndex);
            string value = Encoding.ASCII.GetString(contents, token.Start, token.Length);
            int parsed;
            if (!Int32.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out parsed))
                throw new InvalidDataException("Model 字段不是有效整数：" + capability.StableAddress);
            return parsed;
        }

        internal static int ReadInteger(byte[] contents, string objectName, int columnIndex)
        {
            TokenRange token = FindToken(contents, null, objectName, columnIndex, 0);
            string value = Encoding.ASCII.GetString(contents, token.Start, token.Length);
            int parsed;
            if (!Int32.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out parsed))
                throw new InvalidDataException("Model 字段不是有效整数：" + objectName);
            return parsed;
        }

        internal static byte[] ReplaceInteger(byte[] contents, ModelValidationCapability capability, int value)
        {
            if (capability == null) throw new ArgumentNullException("capability");
            return ReplaceIntegers(contents, new KeyValuePair<ModelValidationCapability, int>[] {
                new KeyValuePair<ModelValidationCapability, int>(capability, value) });
        }

        internal static byte[] ReplaceInteger(byte[] contents, string objectName, int columnIndex, int value)
        {
            return ReplaceToken(contents, FindToken(contents, null, objectName, columnIndex, 0), value);
        }

        internal static byte[] ReplaceIntegers(byte[] contents,
            IEnumerable<KeyValuePair<ModelValidationCapability, int>> replacements)
        {
            if (contents == null) throw new ArgumentNullException("contents");
            if (replacements == null) throw new ArgumentNullException("replacements");
            List<PendingReplacement> pending = new List<PendingReplacement>();
            foreach (KeyValuePair<ModelValidationCapability, int> replacement in replacements)
            {
                ModelValidationCapability capability = replacement.Key;
                if (capability == null) throw new ArgumentNullException("replacements");
                pending.Add(new PendingReplacement(FindToken(contents, capability.Section, capability.ObjectName,
                    capability.ColumnIndex, capability.OccurrenceIndex), replacement.Value));
            }
            pending.Sort((left, right) => left.Token.Start.CompareTo(right.Token.Start));
            int resultLength = contents.Length;
            int sourceEnd = -1;
            foreach (PendingReplacement replacement in pending)
            {
                if (replacement.Token.Start < sourceEnd)
                    throw new InvalidDataException("Model 批量字段替换地址重叠。");
                sourceEnd = replacement.Token.Start + replacement.Token.Length;
                resultLength += replacement.Bytes.Length - replacement.Token.Length;
            }
            if (pending.Count == 0) return (byte[])contents.Clone();
            byte[] result = new byte[resultLength];
            int sourceCursor = 0;
            int targetCursor = 0;
            foreach (PendingReplacement replacement in pending)
            {
                int unchangedLength = replacement.Token.Start - sourceCursor;
                Buffer.BlockCopy(contents, sourceCursor, result, targetCursor, unchangedLength);
                targetCursor += unchangedLength;
                Buffer.BlockCopy(replacement.Bytes, 0, result, targetCursor, replacement.Bytes.Length);
                targetCursor += replacement.Bytes.Length;
                sourceCursor = replacement.Token.Start + replacement.Token.Length;
            }
            Buffer.BlockCopy(contents, sourceCursor, result, targetCursor, contents.Length - sourceCursor);
            return result;
        }

        private static byte[] ReplaceToken(byte[] contents, TokenRange token, int value)
        {
            byte[] replacement = Encoding.ASCII.GetBytes(value.ToString(CultureInfo.InvariantCulture));
            byte[] result = new byte[contents.Length - token.Length + replacement.Length];
            Buffer.BlockCopy(contents, 0, result, 0, token.Start);
            Buffer.BlockCopy(replacement, 0, result, token.Start, replacement.Length);
            Buffer.BlockCopy(contents, token.Start + token.Length, result, token.Start + replacement.Length,
                contents.Length - token.Start - token.Length);
            return result;
        }

        private static TokenRange FindToken(byte[] contents, string expectedSection, string objectName,
            int columnIndex, int occurrenceIndex)
        {
            if (contents == null) throw new ArgumentNullException("contents");
            DocumentIndex index = indexes.GetValue(contents, key => new DocumentIndex(key));
            return index.Find(contents, expectedSection, objectName, columnIndex, occurrenceIndex);
        }
    }
}
