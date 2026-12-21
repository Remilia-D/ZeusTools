using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace ZeusTweaker
{
    public enum ExecutablePatchState
    {
        UnknownVersion,
        Original,
        Applied,
        PartiallyApplied,
        Conflict
    }

    public sealed class ExecutablePatchRange
    {
        public int FileOffset { get; private set; }
        public byte[] OriginalBytes { get; private set; }
        public byte[] PatchedBytes { get; private set; }
        public int Length { get { return OriginalBytes.Length; } }

        private ExecutablePatchRange(int fileOffset, byte[] originalBytes, byte[] patchedBytes)
        {
            FileOffset = fileOffset;
            OriginalBytes = (byte[])originalBytes.Clone();
            PatchedBytes = (byte[])patchedBytes.Clone();
        }

        public static ExecutablePatchRange Create(int fileOffset, byte[] originalBytes, byte[] patchedBytes)
        {
            if (fileOffset < 0 || originalBytes == null || patchedBytes == null || originalBytes.Length == 0 ||
                originalBytes.Length != patchedBytes.Length || fileOffset > Int32.MaxValue - originalBytes.Length)
            {
                throw new ArgumentException("EXE 补丁区间无效。");
            }
            return new ExecutablePatchRange(fileOffset, originalBytes, patchedBytes);
        }
    }

    public sealed class ExecutablePatchVariant
    {
        public string Id { get; private set; }
        public string DisplayName { get; private set; }
        public IList<ExecutablePatchRange> Ranges { get; private set; }

        private ExecutablePatchVariant(string id, string displayName, IEnumerable<ExecutablePatchRange> ranges)
        {
            if (String.IsNullOrWhiteSpace(id) || String.IsNullOrWhiteSpace(displayName) || ranges == null)
                throw new ArgumentException("EXE 补丁档位无效。");
            List<ExecutablePatchRange> ordered = new List<ExecutablePatchRange>(ranges);
            if (ordered.Count == 0 || ordered.Any(range => range == null))
                throw new ArgumentException("EXE 补丁档位缺少有效区间。");
            ordered.Sort(delegate(ExecutablePatchRange left, ExecutablePatchRange right)
            {
                return left.FileOffset.CompareTo(right.FileOffset);
            });
            int end = -1;
            foreach (ExecutablePatchRange range in ordered)
            {
                if (range.FileOffset < end) throw new ArgumentException("同一 EXE 补丁档位的区间重叠。");
                end = range.FileOffset + range.OriginalBytes.Length;
            }
            Id = id;
            DisplayName = displayName;
            Ranges = new ReadOnlyCollection<ExecutablePatchRange>(ordered);
        }

        public static ExecutablePatchVariant Create(string id, string displayName,
            params ExecutablePatchRange[] ranges)
        {
            return new ExecutablePatchVariant(id, displayName, ranges);
        }
    }

    public sealed class ExecutablePatchDefinition
    {
        public string Id { get; private set; }
        public string DisplayName { get; private set; }
        public bool GameplayValidated { get; private set; }
        public IList<ExecutablePatchRange> Ranges { get; private set; }
        public IList<ExecutablePatchVariant> Variants { get; private set; }
        public IList<ExecutablePatchVariant> LegacyRecognitionVariants { get; private set; }
        public IEnumerable<ExecutablePatchVariant> RecognitionVariants
        {
            get { return Variants.Concat(LegacyRecognitionVariants); }
        }
        public string DefaultVariantId { get; private set; }
        internal bool IsRecoveryOnly { get; private set; }
        private bool permitsRetiredRecognition;
        public bool HasSelectableVariants { get { return Variants.Count > 1; } }
        public int ChangedByteCount
        {
            get
            {
                int count = 0;
                foreach (ExecutablePatchRange range in Ranges)
                {
                    for (int i = 0; i < range.OriginalBytes.Length; i++)
                        if (range.OriginalBytes[i] != range.PatchedBytes[i]) count++;
                }
                return count;
            }
        }

        private ExecutablePatchDefinition(string id, string displayName, IEnumerable<ExecutablePatchRange> ranges,
            bool gameplayValidated)
            : this(id, displayName, gameplayValidated,
                new ExecutablePatchVariant[] { ExecutablePatchVariant.Create("enabled", "已启用", ranges.ToArray()) },
                "enabled")
        {
        }

        private ExecutablePatchDefinition(string id, string displayName, bool gameplayValidated,
            IEnumerable<ExecutablePatchVariant> variants, string defaultVariantId)
        {
            if (String.IsNullOrWhiteSpace(id) || String.IsNullOrWhiteSpace(displayName) || variants == null)
                throw new ArgumentException("EXE 补丁定义无效。");
            Id = id;
            DisplayName = displayName;
            List<ExecutablePatchVariant> options = new List<ExecutablePatchVariant>(variants);
            if (options.Count == 0 || options.Any(option => option == null) ||
                options.Select(option => option.Id).Distinct(StringComparer.Ordinal).Count() != options.Count)
                throw new ArgumentException("EXE 补丁定义含有空档位或重复档位。");
            ExecutablePatchVariant baseline = options[0];
            foreach (ExecutablePatchVariant option in options.Skip(1))
            {
                if (option.Ranges.Count != baseline.Ranges.Count)
                    throw new ArgumentException("互斥 EXE 补丁档位的区间形状不一致。");
                for (int i = 0; i < baseline.Ranges.Count; i++)
                {
                    ExecutablePatchRange first = baseline.Ranges[i];
                    ExecutablePatchRange current = option.Ranges[i];
                    if (first.FileOffset != current.FileOffset || first.OriginalBytes.Length != current.OriginalBytes.Length ||
                        !first.OriginalBytes.SequenceEqual(current.OriginalBytes))
                        throw new ArgumentException("互斥 EXE 补丁档位必须使用相同区间和原字节。");
                }
            }
            ExecutablePatchVariant defaultOption = options.FirstOrDefault(option =>
                String.Equals(option.Id, defaultVariantId, StringComparison.Ordinal));
            if (defaultOption == null) throw new ArgumentException("EXE 补丁默认档位不存在。");
            Variants = new ReadOnlyCollection<ExecutablePatchVariant>(options);
            LegacyRecognitionVariants = new ReadOnlyCollection<ExecutablePatchVariant>(new List<ExecutablePatchVariant>());
            DefaultVariantId = defaultVariantId;
            Ranges = defaultOption.Ranges;
            GameplayValidated = gameplayValidated;
        }

        public static ExecutablePatchDefinition Create(string id, string displayName, int fileOffset, byte[] originalBytes, byte[] patchedBytes)
        {
            return Create(id, displayName, fileOffset, originalBytes, patchedBytes, true);
        }

        public static ExecutablePatchDefinition Create(string id, string displayName, int fileOffset,
            byte[] originalBytes, byte[] patchedBytes, bool gameplayValidated)
        {
            return CreateComposite(id, displayName, gameplayValidated,
                new ExecutablePatchRange[] { ExecutablePatchRange.Create(fileOffset, originalBytes, patchedBytes) });
        }

        public static ExecutablePatchDefinition CreateComposite(string id, string displayName,
            bool gameplayValidated, params ExecutablePatchRange[] ranges)
        {
            if (String.IsNullOrWhiteSpace(id) || String.IsNullOrWhiteSpace(displayName) || ranges == null || ranges.Length == 0)
                throw new ArgumentException("EXE 补丁定义无效。");
            List<ExecutablePatchRange> ordered = new List<ExecutablePatchRange>(ranges);
            if (ordered.Any(range => range == null)) throw new ArgumentException("EXE 补丁定义包含空区间。");
            ordered.Sort(delegate(ExecutablePatchRange left, ExecutablePatchRange right)
            {
                return left.FileOffset.CompareTo(right.FileOffset);
            });
            int end = -1;
            bool different = false;
            foreach (ExecutablePatchRange range in ordered)
            {
                if (range.FileOffset < end) throw new ArgumentException("同一 EXE 功能的补丁区间重叠。");
                end = range.FileOffset + range.OriginalBytes.Length;
                for (int i = 0; i < range.OriginalBytes.Length; i++)
                    if (range.OriginalBytes[i] != range.PatchedBytes[i]) different = true;
            }
            if (!different) throw new ArgumentException("EXE 补丁必须改变至少一个字节。");
            return new ExecutablePatchDefinition(id, displayName, ordered, gameplayValidated);
        }

        public static ExecutablePatchDefinition CreateVariantComposite(string id, string displayName,
            bool gameplayValidated, string defaultVariantId, params ExecutablePatchVariant[] variants)
        {
            if (variants == null || variants.Length < 2)
                throw new ArgumentException("互斥 EXE 补丁至少需要两个档位。");
            return new ExecutablePatchDefinition(id, displayName, gameplayValidated, variants, defaultVariantId);
        }

        internal static ExecutablePatchDefinition CreateRecoveryOnly(string id, string displayName,
            ExecutablePatchRange[] originalRanges, ExecutablePatchVariant[] historical)
        {
            if (originalRanges.Any(r => !r.OriginalBytes.SequenceEqual(r.PatchedBytes)))
                throw new ArgumentException("历史恢复目录只能写入原字节。");
            var definition = new ExecutablePatchDefinition(id, displayName, false,
                new[] { ExecutablePatchVariant.Create("original", "原版", originalRanges) }, "original");
            definition.IsRecoveryOnly = true;
            return definition.WithLegacyRecognition(historical);
        }

        internal ExecutablePatchVariant FindVariant(string variantId)
        {
            return Variants.FirstOrDefault(option => String.Equals(option.Id, variantId, StringComparison.Ordinal));
        }

        internal IList<ExecutablePatchRange> RangesFor(string variantId)
        {
            ExecutablePatchVariant option = FindVariant(variantId);
            if (option == null) throw new KeyNotFoundException("未知 EXE 补丁档位：" + variantId);
            return option.Ranges;
        }

        internal ExecutablePatchDefinition WithGameplayValidation(bool gameplayValidated)
        {
            if (IsRecoveryOnly) return CreateRecoveryOnly(Id, DisplayName, Ranges.ToArray(), LegacyRecognitionVariants.ToArray());
            ExecutablePatchDefinition copy = HasSelectableVariants
                ? CreateVariantComposite(Id, DisplayName, gameplayValidated, DefaultVariantId, Variants.ToArray())
                : CreateComposite(Id, DisplayName, gameplayValidated, Ranges.ToArray());
            copy.permitsRetiredRecognition=permitsRetiredRecognition;
            return copy.WithLegacyRecognition(LegacyRecognitionVariants.ToArray());
        }

        // Isolate every public byte array from the private recipe templates. The usual
        // range, variant, original-shape and historical-recognition validation still runs.
        internal ExecutablePatchDefinition CopyIsolated()
        {
            ExecutablePatchDefinition copy = new ExecutablePatchDefinition(Id, DisplayName,
                GameplayValidated, Variants.Select(CopyVariant), DefaultVariantId);
            copy.IsRecoveryOnly = IsRecoveryOnly;
            copy.permitsRetiredRecognition = permitsRetiredRecognition;
            return copy.WithLegacyRecognition(LegacyRecognitionVariants.Select(CopyVariant).ToArray());
        }

        private static ExecutablePatchVariant CopyVariant(ExecutablePatchVariant variant)
        {
            return ExecutablePatchVariant.Create(variant.Id, variant.DisplayName,
                variant.Ranges.Select(range => ExecutablePatchRange.Create(range.FileOffset,
                    range.OriginalBytes, range.PatchedBytes)).ToArray());
        }

        // Historical byte layouts are recognized inputs only. FindVariant and all
        // writers continue selecting exclusively from current writable Variants.
        internal ExecutablePatchDefinition WithRetiredRecognition(params ExecutablePatchVariant[] historical)
        {
            // Recognition-only IDs can never be selected by FindVariant or writers.
            var copy=new ExecutablePatchDefinition(Id,DisplayName,GameplayValidated,Variants,DefaultVariantId);
            copy.permitsRetiredRecognition=true;
            return copy.WithLegacyRecognition(historical);
        }

        internal ExecutablePatchDefinition WithLegacyRecognition(params ExecutablePatchVariant[] historical)
        {
            if (historical == null) throw new ArgumentNullException("historical");
            foreach (ExecutablePatchVariant option in historical)
            {
                if (option == null || option.Id == "original" || (!IsRecoveryOnly && !permitsRetiredRecognition && FindVariant(option.Id) == null) ||
                    option.Ranges.Count != Ranges.Count)
                    throw new ArgumentException("历史识别档位必须对应现有可写档位及同一区间形状。");
                for (int i = 0; i < Ranges.Count; i++)
                {
                    ExecutablePatchRange first = Ranges[i];
                    ExecutablePatchRange current = option.Ranges[i];
                    if (first.FileOffset != current.FileOffset ||
                        !first.OriginalBytes.SequenceEqual(current.OriginalBytes))
                        throw new ArgumentException("历史识别档位必须使用当前登记区间及原字节。");
                }
            }
            ExecutablePatchDefinition copy = new ExecutablePatchDefinition(Id, DisplayName,
                GameplayValidated, Variants, DefaultVariantId);
            copy.IsRecoveryOnly = IsRecoveryOnly;
            copy.permitsRetiredRecognition=permitsRetiredRecognition;
            copy.LegacyRecognitionVariants = new ReadOnlyCollection<ExecutablePatchVariant>(historical.ToList());
            return copy;
        }
    }

    public sealed class ExecutablePatchCatalog
    {
        public const string EngGogBaselineSha256 = "382bcd286192a06eb8fdc45f5c37390a19999f5db9c940c3ce2dfcd775e90a57";
        public const string ChineseCompactBaselineSha256 = "bb2199df9ef654d3e5db87f2fbb411088564c883eeefe3b26477c7e3d55f19fd";
        public string Edition { get; private set; }
        public string BaselineExecutableSha256 { get; private set; }
        public bool GameplayValidated { get; private set; }
        public bool HasGameplayValidatedFeatures { get; private set; }
        public GameVersionFamily Family { get; private set; }
        public IList<ExecutablePatchDefinition> Definitions { get; private set; }
        private static readonly Lazy<IList<ExecutablePatchDefinition>> EngDefinitions =
            new Lazy<IList<ExecutablePatchDefinition>>(() => FreezeDefinitions(BuildEngDefinitions()));
        private static readonly Lazy<IList<ExecutablePatchDefinition>> CompactDefinitions =
            new Lazy<IList<ExecutablePatchDefinition>>(() => FreezeDefinitions(BuildCompactDefinitions()));

        private static IList<ExecutablePatchDefinition> FreezeDefinitions(IList<ExecutablePatchDefinition> definitions)
        {
            // Builders may reuse internal historical ranges; isolate them before caching.
            return definitions.Select(definition => definition.CopyIsolated()).ToList().AsReadOnly();
        }

        private static IList<ExecutablePatchDefinition> CopyDefinitions(IList<ExecutablePatchDefinition> definitions)
        {
            return definitions.Select(definition => definition.CopyIsolated()).ToList();
        }

        private ExecutablePatchCatalog(string edition, string baselineExecutableSha256,
            IList<ExecutablePatchDefinition> definitions, bool gameplayValidated, GameVersionFamily family = GameVersionFamily.EngGog)
        {
            if (!IsSha256(baselineExecutableSha256) || definitions == null || definitions.Count == 0)
            {
                throw new ArgumentException("EXE 补丁目录缺少有效版本指纹或功能定义。");
            }
            Edition = edition;
            BaselineExecutableSha256 = baselineExecutableSha256.ToLowerInvariant();
            Family = family;
            Definitions = new List<ExecutablePatchDefinition>(definitions).AsReadOnly();
            bool allValidated = true;
            bool anyValidated = false;
            foreach (ExecutablePatchDefinition definition in Definitions)
            {
                allValidated = allValidated && definition.GameplayValidated;
                anyValidated = anyValidated || definition.GameplayValidated;
            }
            GameplayValidated = gameplayValidated && allValidated;
            HasGameplayValidatedFeatures = anyValidated;
        }

        public static ExecutablePatchCatalog ForEngGog()
        {
            return ForEngGog(EngGogBaselineSha256);
        }

        public static ExecutablePatchCatalog ForEngGog(string baselineSha256)
        {
            ValidateRegisteredBaseline(baselineSha256, GameVersionFamily.EngGog);
            return new ExecutablePatchCatalog("Zeus and Poseidon ENG GOG", baselineSha256,
                CopyDefinitions(EngDefinitions.Value), false, GameVersionFamily.EngGog);
        }

        private static IList<ExecutablePatchDefinition> BuildEngDefinitions()
        {
            ExecutablePatchDefinition sanctuary = ExecutablePatchDefinition.Create(
                "sanctuary-count", "解除圣所数量上限", 0xE5F60,
                new byte[] { 0x56, 0x57, 0x33, 0xFF, 0xBE, 0xD8, 0x5D, 0xEF, 0x00 },
                new byte[] { 0x31, 0xC0, 0xC3, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90 }, false);
            List<ExecutablePatchDefinition> definitions = new List<ExecutablePatchDefinition> { sanctuary };
            definitions.AddRange(GameplayRulePatchCatalog.CreateDefinitions(GameVersionFamily.EngGog));
            definitions.AddRange(ProductionPatchCandidateCatalog.CreateDefinitions(GameVersionFamily.EngGog));
            definitions.AddRange(StorehousePatchCandidateCatalog.CreateDefinitions(GameVersionFamily.EngGog));
            definitions.Add(GranaryPatchCandidateCatalog.CreateEngDefinition());
            definitions.AddRange(MarketStockGeneration3.Definitions(GameVersionFamily.EngGog));
            definitions.AddRange(RoamingDistancePatchCatalog.CreateDefinitions(GameVersionFamily.EngGog));
            definitions.AddRange(AnnualTradePatchCatalog.CreateDefinitions(GameVersionFamily.EngGog));
            definitions.AddRange(TradeStoragePatchCatalog.CreateDefinitions(GameVersionFamily.EngGog));
            definitions.AddRange(StorageLogisticsPatchCatalog.CreateDefinitions(GameVersionFamily.EngGog));
            definitions.AddRange(TradeLogisticsPatchCatalog.CreateDefinitions(GameVersionFamily.EngGog));
            definitions.AddRange(SanctuaryPrayerPatchCatalog.CreateDefinitions(GameVersionFamily.EngGog));

            return definitions;
        }

        public static ExecutablePatchCatalog ForChineseCompact()
        {
            return ForChineseCompact(ChineseCompactBaselineSha256);
        }

        public static ExecutablePatchCatalog ForChineseCompact(string baselineSha256)
        {
            ValidateRegisteredBaseline(baselineSha256, GameVersionFamily.ChineseCompact);
            return new ExecutablePatchCatalog("Zeus and Poseidon 波塞冬汉化版", baselineSha256,
                CopyDefinitions(CompactDefinitions.Value), false, GameVersionFamily.ChineseCompact);
        }

        private static IList<ExecutablePatchDefinition> BuildCompactDefinitions()
        {
            ExecutablePatchDefinition sanctuary = ExecutablePatchDefinition.Create(
                "sanctuary-count", "解除圣所数量上限", 0xE5F60,
                new byte[] { 0x56, 0x57, 0x33, 0xFF, 0xBE, 0xD8, 0x5D, 0xEF, 0x00 },
                new byte[] { 0x31, 0xC0, 0xC3, 0x90, 0x90, 0x90, 0x90, 0x90, 0x90 }, false);
            List<ExecutablePatchDefinition> definitions = new List<ExecutablePatchDefinition> { sanctuary };
            definitions.AddRange(GameplayRulePatchCatalog.CreateDefinitions(GameVersionFamily.ChineseCompact));
            definitions.AddRange(ProductionPatchCandidateCatalog.CreateDefinitions(GameVersionFamily.ChineseCompact));
            definitions.AddRange(StorehousePatchCandidateCatalog.CreateDefinitions(GameVersionFamily.ChineseCompact));
            definitions.Add(GranaryPatchCandidateCatalog.CreateChineseDefinition());
            definitions.AddRange(MarketStockGeneration3.Definitions(GameVersionFamily.ChineseCompact));
            definitions.AddRange(RoamingDistancePatchCatalog.CreateDefinitions(GameVersionFamily.ChineseCompact));
            definitions.AddRange(AnnualTradePatchCatalog.CreateDefinitions(GameVersionFamily.ChineseCompact));
            definitions.AddRange(TradeStoragePatchCatalog.CreateDefinitions(GameVersionFamily.ChineseCompact));
            definitions.AddRange(StorageLogisticsPatchCatalog.CreateDefinitions(GameVersionFamily.ChineseCompact));
            definitions.AddRange(TradeLogisticsPatchCatalog.CreateDefinitions(GameVersionFamily.ChineseCompact));
            definitions.AddRange(SanctuaryPrayerPatchCatalog.CreateDefinitions(GameVersionFamily.ChineseCompact));

            return definitions;
        }

        public static ExecutablePatchCatalog ForChineseGranaryCandidate()
        {
            return ForChineseCompact(GranaryPatchCandidateCatalog.ChineseBaselineSha256);
        }

        public static ExecutablePatchCatalog ForGranaryCandidateFile(string executablePath)
        {
            if (String.IsNullOrWhiteSpace(executablePath)) throw new ArgumentException("缺少 Zeus.exe 路径。", "executablePath");
            if (!File.Exists(executablePath)) throw new FileNotFoundException("缺少目标 Zeus.exe。", executablePath);
            GameVersionIdentityCatalog catalog = GameVersionIdentityCatalog.LoadEmbedded();
            GameVersionIdentity identity = GameVersionIdentityService.InspectExecutable(executablePath,
                new PhysicalModelFileOperations(), new WindowsGameProcessInspector(), catalog);
            if (identity == null || identity.Family == GameVersionFamily.Unknown)
                throw new InvalidDataException("无法识别 Zeus.exe 版本身份，禁止打开粮仓候选。");
            if (identity.Family == GameVersionFamily.ChineseCompact)
                return ForChineseCompact(!String.IsNullOrEmpty(identity.BaselineSha256) ? identity.BaselineSha256 : ChineseCompactBaselineSha256);
            if (identity.Family == GameVersionFamily.EngGog)
                return ForEngGog();
            throw new InvalidOperationException("当前版本（" + identity.Edition + "）未开放粮仓候选修改。");
        }

        private static GameVersionIdentityCatalog registeredBaseStates;

        private static void ValidateRegisteredBaseline(string fingerprint, GameVersionFamily family)
        {
            if (registeredBaseStates == null) registeredBaseStates = GameVersionIdentityCatalog.LoadEmbedded();
            GameVersionIdentity identity = registeredBaseStates.Find(fingerprint ?? String.Empty);
            if (identity == null || identity.Family != family)
                throw new InvalidDataException("EXE 功能目录只接受该版本家族中已登记的干净状态指纹。");
        }

        internal static ExecutablePatchCatalog CreateForTesting(string baselineExecutableSha256, params ExecutablePatchDefinition[] definitions)
        {
            return new ExecutablePatchCatalog("test fixture", baselineExecutableSha256, definitions, true, GameVersionFamily.EngGog);
        }

        internal static ExecutablePatchCatalog CreateForTesting(string baselineExecutableSha256,
            GameVersionFamily family, params ExecutablePatchDefinition[] definitions)
        {
            return new ExecutablePatchCatalog("test fixture", baselineExecutableSha256, definitions, true, family);
        }

        internal ExecutablePatchDefinition Find(string id)
        {
            foreach (ExecutablePatchDefinition definition in Definitions)
            {
                if (String.Equals(definition.Id, id, StringComparison.Ordinal)) return definition;
            }
            throw new KeyNotFoundException("未知 EXE 功能：" + id);
        }

        private static bool IsSha256(string value)
        {
            if (String.IsNullOrEmpty(value) || value.Length != 64) return false;
            foreach (char character in value)
            {
                if (!Uri.IsHexDigit(character)) return false;
            }
            return true;
        }
    }

    public sealed class ExecutablePatchInspection
    {
        public string ExecutablePath { get; private set; }
        public string Fingerprint { get; private set; }
        public bool SupportedVersion { get; private set; }
        public string Message { get; private set; }
        public IDictionary<string, ExecutablePatchState> PatchStates { get; private set; }
        public IDictionary<string, string> CurrentVariantIds { get; private set; }
        public IDictionary<string, ExecutablePatchState> LocalByteStates { get; private set; }
        public IDictionary<string, string> LocalByteVariantIds { get; private set; }
        public IList<string> LegacyByteLayoutFeatureIds { get; private set; }

        public bool RequiresByteLayoutUpgrade(string featureId)
        {
            return SupportedVersion && LegacyByteLayoutFeatureIds.Contains(featureId);
        }

        internal ExecutablePatchInspection(string executablePath, string fingerprint, bool supportedVersion,
            string message, IDictionary<string, ExecutablePatchState> patchStates,
            IDictionary<string, string> currentVariantIds = null,
            IDictionary<string, ExecutablePatchState> localByteStates = null,
            IDictionary<string, string> localByteVariantIds = null,
            IEnumerable<string> legacyByteLayoutFeatureIds = null)
        {
            ExecutablePath = executablePath;
            Fingerprint = fingerprint;
            SupportedVersion = supportedVersion;
            Message = message;
            PatchStates = patchStates;
            CurrentVariantIds = currentVariantIds == null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(currentVariantIds, StringComparer.Ordinal);
            LocalByteStates = localByteStates == null
                ? new Dictionary<string, ExecutablePatchState>(patchStates, StringComparer.Ordinal)
                : new Dictionary<string, ExecutablePatchState>(localByteStates, StringComparer.Ordinal);
            LocalByteVariantIds = localByteVariantIds == null
                ? new Dictionary<string, string>(CurrentVariantIds, StringComparer.Ordinal)
                : new Dictionary<string, string>(localByteVariantIds, StringComparer.Ordinal);
            LegacyByteLayoutFeatureIds = new ReadOnlyCollection<string>(
                (legacyByteLayoutFeatureIds ?? Enumerable.Empty<string>()).ToList());
        }

        public ExecutablePatchState StateFor(string id)
        {
            if (ExecutableFeatureGroupRules.IsGroupId(id)) return ExecutableFeatureGroupRules.StateFor(id, this);
            if (ProductionPatchCandidateCatalog.IsLegacyAliasId(id))
            {
                IList<string> targetIds = ProductionPatchCandidateCatalog.LegacyAliasTargetIds(id);
                bool anyApplied = false;
                foreach (string targetId in targetIds)
                {
                    ExecutablePatchState targetState;
                    if (!PatchStates.TryGetValue(targetId, out targetState))
                        return ExecutablePatchState.UnknownVersion;
                    if (targetState != ExecutablePatchState.Original && targetState != ExecutablePatchState.Applied)
                        return targetState;
                    anyApplied = anyApplied || targetState == ExecutablePatchState.Applied;
                }
                return anyApplied ? ExecutablePatchState.Applied : ExecutablePatchState.Original;
            }
            ExecutablePatchState state;
            return PatchStates.TryGetValue(id, out state) ? state : ExecutablePatchState.UnknownVersion;
        }

        public string VariantFor(string id)
        {
            if (ExecutableFeatureGroupRules.IsGroupId(id)) return ExecutableFeatureGroupRules.VariantFor(id, this);
            if (ProductionPatchCandidateCatalog.IsLegacyAliasId(id))
            {
                IList<string> targetIds = ProductionPatchCandidateCatalog.LegacyAliasTargetIds(id);
                string commonVariant = null;
                foreach (string targetId in targetIds)
                {
                    ExecutablePatchState state;
                    if (!PatchStates.TryGetValue(targetId, out state) || state != ExecutablePatchState.Applied)
                        return null;
                    string targetVariant;
                    if (!CurrentVariantIds.TryGetValue(targetId, out targetVariant) || String.IsNullOrEmpty(targetVariant))
                        return null;
                    if (commonVariant == null) commonVariant = targetVariant;
                    else if (!String.Equals(commonVariant, targetVariant, StringComparison.Ordinal)) return null;
                }
                return commonVariant;
            }
            string variant;
            return CurrentVariantIds.TryGetValue(id, out variant) ? variant : null;
        }

        public ExecutablePatchState LocalByteStateFor(string id)
        {
            ExecutablePatchState state;
            return LocalByteStates.TryGetValue(id, out state) ? state : ExecutablePatchState.UnknownVersion;
        }

        public string LocalByteVariantFor(string id)
        {
            string variant;
            return LocalByteVariantIds.TryGetValue(id, out variant) ? variant : null;
        }
    }

    public sealed class ExecutablePatchPlan
    {
        public string Id { get; private set; }
        public string DisplayName { get; private set; }
        public string InputFingerprint { get; private set; }
        public string OutputFingerprint { get; private set; }
        public ExecutablePatchState CurrentState { get; private set; }
        public bool EnablePatch { get; private set; }
        public string VariantId { get; private set; }
        public IDictionary<string, string> TargetVariants { get; private set; }
        public string Preview { get; private set; }
        public byte[] InputBytes { get; private set; }
        public byte[] OutputBytes { get; private set; }
        public IList<ExecutablePatchRange> Ranges { get; private set; }
        public IList<ExecutablePatchRange> ChangedRanges { get { return Ranges; } }

        internal ExecutablePatchPlan(ExecutablePatchDefinition definition, byte[] input, byte[] output,
            string inputFingerprint, ExecutablePatchState currentState, bool enablePatch, string variantId = null)
            : this(definition.Id, definition.DisplayName, definition.Ranges, input, output,
                inputFingerprint, currentState, enablePatch, variantId, null)
        {
        }

        internal ExecutablePatchPlan(string id, string displayName, IList<ExecutablePatchRange> ranges,
            byte[] input, byte[] output, string inputFingerprint, ExecutablePatchState currentState,
            bool enablePatch, string variantId, IDictionary<string, string> targetVariants)
        {
            // All plan builders edit a fully stripped snapshot. Complete the
            // inner PE first, including empty-container removal, then reattach
            // the strictly verified input stack once. This preserves every
            // enabled outer fix and its adventure revision while recomputing
            // metadata from the final inner length/hash after range changes.
            byte[] completedBase = ManagedFrameState.FinishPlan(output);
            output = ExecutableCompatibilityLayers.TransformBasePreservingAttachedLayers(input,
                delegate(byte[] originalBase) { return completedBase; });
            Id = id;
            DisplayName = displayName;
            InputBytes = input;
            OutputBytes = output;
            Ranges = ranges == null ? (IList<ExecutablePatchRange>)new ExecutablePatchRange[0] : new List<ExecutablePatchRange>(ranges).AsReadOnly();
            InputFingerprint = inputFingerprint;
            OutputFingerprint = ModelEditService.Sha256(output);
            CurrentState = currentState;
            EnablePatch = enablePatch;
            VariantId = variantId;
            TargetVariants = targetVariants == null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(targetVariants, StringComparer.Ordinal);
            List<string> rangeDescriptions = new List<string>();
            int changedBytes = 0;
            foreach (ExecutablePatchRange range in ranges)
            {
                rangeDescriptions.Add("0x" + range.FileOffset.ToString("X", CultureInfo.InvariantCulture) + "（" + range.OriginalBytes.Length + " 字节）");
                for (int i = 0; i < range.OriginalBytes.Length; i++)
                {
                    int offset = range.FileOffset + i;
                    byte inByte = (input != null && offset < input.Length) ? input[offset] : (byte)0;
                    byte outByte = (output != null && offset < output.Length) ? output[offset] : (byte)0;
                    if (input == null || output == null || offset >= input.Length || offset >= output.Length || inByte != outByte)
                    {
                        changedBytes++;
                    }
                }
            }
            List<string> targetDescriptions = new List<string>();
            foreach (KeyValuePair<string, string> target in TargetVariants.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                targetDescriptions.Add(target.Key + "=" + target.Value);
            Preview = displayName + ": " + DescribeState(currentState) + " → " +
                (enablePatch ? "已启用" : "已恢复") + Environment.NewLine +
                (String.IsNullOrEmpty(variantId) ? String.Empty : "目标档位：" + variantId + Environment.NewLine) +
                (targetDescriptions.Count == 0 ? String.Empty : "组合档位：" + String.Join("、", targetDescriptions.ToArray()) + Environment.NewLine) +
                "登记区间：" + ranges.Count + " 段；实际变化字节：" + changedBytes + Environment.NewLine +
                String.Join("、", rangeDescriptions.ToArray()) + Environment.NewLine +
                "输入 SHA-256：" + inputFingerprint + Environment.NewLine +
                "输出 SHA-256：" + OutputFingerprint + Environment.NewLine +
                "只替换登记的功能区间；其他已识别字节保持不变。";
            if (TargetVariants.Keys.Any(RetiredMarketPatchCatalog.IsCandidateId))
                Preview += Environment.NewLine + "市场备货量：新档切换保留库存和实载。切回原版前，先完成在途配送及返还，保存并退出游戏。旧市场标记须先用对应旧版本结束运输。";
        }

        internal static string DescribeState(ExecutablePatchState state)
        {
            switch (state)
            {
                case ExecutablePatchState.Original: return "原版";
                case ExecutablePatchState.Applied: return "已应用";
                case ExecutablePatchState.PartiallyApplied: return "部分应用";
                case ExecutablePatchState.Conflict: return "冲突";
                default: return "未知版本";
            }
        }
    }

    public sealed class ExecutablePatchOperationResult
    {
        public bool Succeeded { get; private set; }
        public bool TargetMatchesExpectedState { get; private set; }
        public string Message { get; private set; }
        public string Fingerprint { get; private set; }

        internal ExecutablePatchOperationResult(bool succeeded, bool targetMatchesExpectedState,
            string message, string fingerprint)
        {
            Succeeded = succeeded;
            TargetMatchesExpectedState = targetMatchesExpectedState;
            Message = message;
            Fingerprint = fingerprint;
        }
    }

    public sealed class ExecutablePatchService
    {


        public const string SanctuaryPatchId = "sanctuary-count";
        public const string AnimationPatchId = "animation-slow-fix";
        private readonly string targetDirectory;
        private readonly string executablePath;
        private readonly ExecutablePatchCatalog catalog;
        private readonly IModelFileOperations files;
        internal IModelFileOperations OperationFiles { get { return files; } }
        private readonly IGameProcessInspector gameProcesses;
        private readonly ResolutionExecutableCandidateCatalog resolutionCandidates;
        private ExecutablePatchPlan pendingPlan;
        private readonly Dictionary<string, bool> pendingIntents = new Dictionary<string, bool>(StringComparer.Ordinal);

        internal bool HasUnappliedDrafts { get { return pendingPlan != null || pendingIntents.Count != 0; } }



        public bool GameplayValidated { get { return catalog.GameplayValidated; } }

        public string TargetDirectory { get { return targetDirectory; } }

        internal ZeusApplicationService CreateApplicationService()
        {
            return new ZeusApplicationService(targetDirectory, files, gameProcesses);
        }

        public bool HasGameplayValidatedFeatures { get { return catalog.HasGameplayValidatedFeatures; } }

        public IList<ExecutablePatchDefinition> Definitions { get { return catalog.Definitions; } }

        public IDictionary<string, bool> PendingIntents
        {
            get { return new Dictionary<string, bool>(pendingIntents, StringComparer.Ordinal); }
        }

        public bool IsGameplayValidated(string patchId) { return catalog.Find(patchId).GameplayValidated; }


        public ExecutablePatchService(string targetDirectory, ExecutablePatchCatalog catalog)
            : this(targetDirectory, catalog, new PhysicalModelFileOperations(), new WindowsGameProcessInspector())
        {
        }

        public ExecutablePatchService(string targetDirectory, ExecutablePatchCatalog catalog,
            IModelFileOperations files, IGameProcessInspector gameProcesses)
            : this(targetDirectory, catalog, files, gameProcesses, null)
        {
        }

        internal static ExecutablePatchService CreateWithPackagedResolutionCandidates(
            string targetDirectory, ExecutablePatchCatalog catalog,
            IModelFileOperations files, IGameProcessInspector gameProcesses)
        {
            string manifest = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "resolution-exe-candidates.json");
            ResolutionExecutableCandidateCatalog candidates = File.Exists(manifest)
                ? ResolutionExecutableCandidateCatalog.Load(manifest) : null;
            return new ExecutablePatchService(targetDirectory, catalog, files, gameProcesses, candidates);
        }

        internal ExecutablePatchService(string targetDirectory, ExecutablePatchCatalog catalog,
            IModelFileOperations files, IGameProcessInspector gameProcesses,
            ResolutionExecutableCandidateCatalog resolutionCandidates)
        {
            if (catalog == null || files == null || gameProcesses == null) throw new ArgumentNullException();
            this.targetDirectory = Path.GetFullPath(targetDirectory);
            if (HasReparsePointInPath(this.targetDirectory))
            {
                throw new InvalidDataException("目标游戏路径包含 junction 或符号链接；为避免写错目录，EXE 功能保持禁用。");
            }
            executablePath = Path.Combine(this.targetDirectory, "Zeus.exe");
            this.catalog = catalog;
            this.files = files;
            this.gameProcesses = gameProcesses;
            this.resolutionCandidates = resolutionCandidates;
            EnsureSafeExecutablePath();
            if (!files.FileExists(executablePath)) throw new FileNotFoundException("目标目录缺少 Zeus.exe。", executablePath);
            ValidateCatalog();
        }

        public ExecutablePatchInspection Inspect()
        {
            EnsureSafeExecutablePath();
            return InspectBytes(files.ReadAllBytes(executablePath));
        }

        internal ExecutableReadSnapshot ReadSnapshot()
        {
            EnsureSafeExecutablePath();
            byte[] input = files.ReadAllBytes(executablePath);
            return new ExecutableReadSnapshot(this, input, InspectBytes(input));
        }

        internal bool VerifyPlanInput(ExecutablePatchPlan plan, out string reason)
        {
            reason = null;
            if (plan == null)
            {
                reason = "EXE 恢复计划缺少输入快照。";
                return false;
            }
            try
            {
                EnsureSafeExecutablePath();
                if (!files.FileExists(executablePath))
                {
                    reason = "恢复预览后 Zeus.exe 缺失。";
                    return false;
                }
                byte[] current = files.ReadAllBytes(executablePath);
                string fingerprint = ModelEditService.Sha256(current);
                if (!String.Equals(fingerprint, plan.InputFingerprint, StringComparison.OrdinalIgnoreCase))
                {
                    reason = "Zeus.exe 在恢复预览后发生变化；CAS 拒绝覆盖外部修改。";
                    return false;
                }
                ExecutablePatchInspection inspection = InspectBytes(current);
                if (!inspection.SupportedVersion || inspection.PatchStates.Values.Any(state =>
                    state != ExecutablePatchState.Original && state != ExecutablePatchState.Applied))
                {
                    reason = "Zeus.exe 身份或受管理功能字节状态无法通过复核；拒绝应用旧计划。";
                    return false;
                }
                return true;
            }
            catch (Exception error)
            {
                reason = "EXE 输入复核失败；没有恢复文件：" + error.Message;
                return false;
            }
        }

        public ExecutablePatchPlan CreatePlan(string patchId, bool enablePatch)
        {
            // Boolean and candidate editors share dependency completion, exact
            // historical upgrades and final PE structure before creating a plan.
            return CreateUnifiedProfilePlan(new Dictionary<string, bool> { { patchId, enablePatch } }, null, false);
        }

        /// <summary>
        /// Builds a combined fixed-tier plan for the registered ENG mechanisms.
        /// Gameplay-validation metadata remains descriptive; version and byte-state gates apply.
        /// </summary>
        internal ExecutablePatchPlan CreateProductionCandidatePlan(IDictionary<string, string> variantIds)
        {
            Dictionary<string, string> normalizedVariantIds =
                ProductionPatchCandidateCatalog.ExpandLegacyOrdinaryTargetMap(ExecutableFeatureGroupRules.ExpandTargets(variantIds));
            if (variantIds == null || !normalizedVariantIds.Keys.Any(ProductionPatchCandidateCatalog.IsOrdinaryGroupId) ||
                !normalizedVariantIds.ContainsKey(ProductionPatchCandidateCatalog.HorseMaximumId) ||
                !normalizedVariantIds.ContainsKey(ProductionPatchCandidateCatalog.ChariotMaximumId) ||
                normalizedVariantIds.Keys.Any(id => id != "sanctuary-count" && !GameplayRulePatchCatalog.IsCandidateId(id) && !ProductionPatchCandidateCatalog.IsCandidateId(id) &&
                    !StorehousePatchCandidateCatalog.IsCandidateId(id) &&
                    !GranaryPatchCandidateCatalog.IsCandidateId(id) && !RetiredMarketPatchCatalog.IsCandidateId(id) &&
                    !RoamingDistancePatchCatalog.IsCandidateId(id) && !AnnualTradePatchCatalog.IsCandidateId(id) &&
                    !TradeStoragePatchCatalog.IsCandidateId(id) && !LogisticsFeatureRules.IsCandidateId(id)))
                throw new ArgumentException("T08/T09/T10 候选方案必须明确选择至少一个普通产业组、马匹和战车；可同时指定货栈与粮仓容量。", "variantIds");
            EnsureSafeExecutablePath();
            byte[] input = files.ReadAllBytes(executablePath);
            ExecutablePatchInspection inspection = InspectBytes(input);
            if (!inspection.SupportedVersion)
                throw new InvalidDataException("EXE 版本指纹不匹配；组合候选只接受已登记的基准及已知变体。");
            TradeStoragePatchCatalog.CompleteTargets(normalizedVariantIds, inspection);
            BatchBComponentRules.CompleteTargets(normalizedVariantIds, inspection);
            LogisticsFeatureRules.CompleteTargets(normalizedVariantIds, inspection);
            foreach (KeyValuePair<string, ExecutablePatchState> pair in inspection.PatchStates)
                if (pair.Value == ExecutablePatchState.PartiallyApplied || pair.Value == ExecutablePatchState.Conflict ||
                    pair.Value == ExecutablePatchState.UnknownVersion)
                    throw new InvalidDataException("发现部分应用、冲突或未知状态；T08/T09/T10 候选写入已阻止：" + pair.Key);

            byte[] output = PeSectionService.EnsureContainerSection(ExecutableCompatibilityLayers.EntityEditableBytes(input), catalog.Family);
            MarketStock09Layout.NormalizeHistorical(ref output, catalog);
            List<ExecutablePatchRange> planRanges = new List<ExecutablePatchRange>();
            Dictionary<string, string> targets = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> intent in normalizedVariantIds.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (intent.Key != "sanctuary-count" && !GameplayRulePatchCatalog.IsCandidateId(intent.Key) && !ProductionPatchCandidateCatalog.IsCandidateId(intent.Key) &&
                    !StorehousePatchCandidateCatalog.IsCandidateId(intent.Key) &&
                    !GranaryPatchCandidateCatalog.IsCandidateId(intent.Key) && !RetiredMarketPatchCatalog.IsCandidateId(intent.Key) &&
                    !RoamingDistancePatchCatalog.IsCandidateId(intent.Key) && !AnnualTradePatchCatalog.IsCandidateId(intent.Key) &&
                    !TradeStoragePatchCatalog.IsCandidateId(intent.Key) && !LogisticsFeatureRules.IsCandidateId(intent.Key))
                    throw new InvalidOperationException("T08/T09/T10 候选入口不接受其它 EXE 功能：" + intent.Key);
                ExecutablePatchDefinition definition = catalog.Find(intent.Key);
                RequireRetiredResourceRestoreOnly(definition, intent.Value);
                ExecutablePatchState state = inspection.StateFor(intent.Key);
                if (state != ExecutablePatchState.Original && state != ExecutablePatchState.Applied)
                    throw new InvalidDataException("候选当前状态不支持切档或恢复：" + intent.Key);
                ExecutablePatchVariant target = definition.FindVariant(intent.Value);
                if (intent.Key == "sanctuary-count" && intent.Value == "original")
                {
                    ApplyDefinition(output, definition, false);
                    planRanges.AddRange(definition.Ranges);
                    targets.Add(intent.Key, intent.Value);
                    continue;
                }
                if (!definition.HasSelectableVariants &&
                    (String.Equals(intent.Value, "enabled", StringComparison.Ordinal) ||
                     String.Equals(intent.Value, "true", StringComparison.Ordinal)))
                {
                    ApplyDefinition(output, definition, true);
                    planRanges.AddRange(definition.Ranges);
                    targets.Add(intent.Key, "enabled");
                    continue;
                }
                if (target == null)
                    throw new ArgumentException("未知候选档位：" + intent.Key + "=" + intent.Value);
                ApplyDefinition(output, definition, intent.Value);
                planRanges.AddRange(target.Ranges);
                targets.Add(intent.Key, intent.Value);
            }
            ExecutablePatchState aggregateState = inspection.PatchStates.Values.Any(state => state == ExecutablePatchState.Applied)
                ? ExecutablePatchState.Applied : ExecutablePatchState.Original;
            bool enablePatch = targets.Values.Any(value => !String.Equals(value, "original", StringComparison.Ordinal));
            pendingPlan = new ExecutablePatchPlan("production-candidate-combined",
                "T08 产业产量与 T09/T10 仓储容量候选组合", planRanges, input, output,
                ModelEditService.Sha256(input), aggregateState, enablePatch,
                null, targets);
            pendingIntents.Clear();
            return pendingPlan;
        }

        internal ExecutablePatchPlan CreateGranaryCandidatePlan(string variantId)
        {
            if (String.IsNullOrWhiteSpace(variantId))
                throw new ArgumentException("必须选择粮仓容量档位。", "variantId");
            return CreateUnifiedProfilePlan(null,
                new Dictionary<string, string> { { GranaryPatchCandidateCatalog.GranaryCapacityId, variantId } }, false);
        }

        /// <summary>
        /// Builds one EXE plan for a set of typed profile intents. Every item passes the
        /// same version, structure and conflict gates as CreatePlan; the resulting plan is
        /// based on one input snapshot so several toggles cannot stale one another.
        /// </summary>
        public ExecutablePatchPlan CreateCombinedPlan(IDictionary<string, bool> intents)
        {
            return CreateUnifiedProfilePlan(intents, null, false);
        }

        /// <summary>
        /// Builds one family-specific plan for all EXE profile intent, including registered
        /// fixed tiers. This instance method binds the plan and CAS output to one file snapshot.
        /// </summary>
        internal ExecutablePatchPlan CreateUnifiedProfilePlan(IDictionary<string, bool> toggleIntents,
            IDictionary<string, string> candidateIntents, bool candidateTesting)
        {
            return CreateUnifiedProfilePlanFromSnapshot(toggleIntents, candidateIntents, candidateTesting, ReadSnapshot());
        }

        internal ExecutablePatchPlan CreateUnifiedProfilePlanFromSnapshot(IDictionary<string, bool> toggleIntents,
            IDictionary<string, string> candidateIntents, bool candidateTesting, ExecutableReadSnapshot snapshot)
        {
            Dictionary<string, bool> normalizedToggles = toggleIntents == null
                ? new Dictionary<string, bool>(StringComparer.Ordinal)
                : new Dictionary<string, bool>(toggleIntents, StringComparer.Ordinal);
            Dictionary<string, string> candidateInputs = candidateIntents == null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(candidateIntents, StringComparer.Ordinal);
            if (toggleIntents != null && candidateIntents != null &&
                toggleIntents.Keys.Intersect(candidateIntents.Keys, StringComparer.Ordinal).Any())
                throw new InvalidDataException("同一 EXE 功能不能同时声明布尔开关和固定档位。");
            foreach (string groupId in normalizedToggles.Keys.Where(ExecutableFeatureGroupRules.IsGroupId).ToArray())
            {
                candidateInputs.Add(groupId, normalizedToggles[groupId] ? "enabled" : "original");
                normalizedToggles.Remove(groupId);
            }
            // Explicit physical requests override historical scope aliases for both profile formats.
            foreach (string groupId in normalizedToggles.Keys.Where(ProductionPatchCandidateCatalog.IsOrdinaryGroupId).ToArray())
            {
                candidateInputs.Add(groupId, normalizedToggles[groupId] ? "64" : "original");
                normalizedToggles.Remove(groupId);
            }
            foreach (string legacyAlias in new[]
            {
                ProductionPatchCandidateCatalog.LegacyOrdinaryProductionId,
                ProductionPatchCandidateCatalog.LegacyRemainingOrdinaryProductionId,
                ProductionPatchCandidateCatalog.FarmWorkshopId
            })
            {
                bool legacyEnable;
                if (!normalizedToggles.TryGetValue(legacyAlias, out legacyEnable)) continue;
                normalizedToggles.Remove(legacyAlias);
                if (!candidateInputs.ContainsKey(legacyAlias))
                    candidateInputs.Add(legacyAlias, legacyEnable ? "64" : "original");
            }
            foreach (string tradeId in new[] { AnnualTradePatchCatalog.QuantityId, AnnualTradePatchCatalog.UnlimitedId })
            {
                bool enabled;
                if (!normalizedToggles.TryGetValue(tradeId, out enabled)) continue;
                candidateInputs.Add(tradeId, enabled ? catalog.Find(tradeId).DefaultVariantId : "original");
                normalizedToggles.Remove(tradeId);
            }
            foreach (string id in normalizedToggles.Keys.Where(BatchBComponentRules.IsCandidateId).ToArray())
            {
                candidateInputs.Add(id, normalizedToggles[id] ? "enabled" : "original");
                normalizedToggles.Remove(id);
            }
            Dictionary<string, string> normalizedCandidates =
                ProductionPatchCandidateCatalog.ExpandLegacyOrdinaryTargetMap(ExecutableFeatureGroupRules.ExpandTargets(candidateInputs));

            foreach (string id in normalizedToggles.Keys.Where(id => TradeStoragePatchCatalog.IsCandidateId(id) ||
                LogisticsFeatureRules.IsCandidateId(id) || RetiredMarketPatchCatalog.IsCandidateId(id)).ToArray())
            {
                normalizedCandidates.Add(id, normalizedToggles[id] ? catalog.Find(id).DefaultVariantId : "original");
                normalizedToggles.Remove(id);
            }

            int toggleCount = normalizedToggles.Count;
            int candidateCount = normalizedCandidates.Count;
            if (toggleCount + candidateCount == 0)
                throw new ArgumentException("组合 EXE 方案不能为空。", "toggleIntents");

            EnsureSafeExecutablePath();
            if (snapshot == null) throw new ArgumentNullException("snapshot");
            byte[] input = snapshot.CopyBytes(this);
            ExecutablePatchInspection inspection = snapshot.Inspection;
            if (!inspection.SupportedVersion) throw new InvalidDataException("EXE 版本指纹不匹配；未知版本不允许导入方案。");
            TradeStoragePatchCatalog.CompleteTargets(normalizedCandidates, inspection);
            BatchBComponentRules.CompleteTargets(normalizedCandidates, inspection);
            LogisticsFeatureRules.CompleteTargets(normalizedCandidates, inspection);
            foreach (KeyValuePair<string, ExecutablePatchState> pair in inspection.PatchStates)
                if (pair.Value != ExecutablePatchState.Original && pair.Value != ExecutablePatchState.Applied)
                    throw new InvalidDataException("发现未知、部分应用或冲突的 EXE 功能区间；所有写入均已阻止：" + pair.Key);

            HashSet<string> candidateIds = new HashSet<string>(ProductionPatchCandidateCatalog.OrdinaryGroupIds
                .Concat(new[]
            {
                ProductionPatchCandidateCatalog.HorseMaximumId,
                ProductionPatchCandidateCatalog.ChariotMaximumId,
                StorehousePatchCandidateCatalog.StorehouseCapacityId,
                GranaryPatchCandidateCatalog.GranaryCapacityId,
                RetiredMarketPatchCatalog.StockId,
                RoamingDistancePatchCatalog.CityServiceId,
                RoamingDistancePatchCatalog.MarketDeliveryId,
                AnnualTradePatchCatalog.QuantityId,
                AnnualTradePatchCatalog.UnlimitedId,
                TradeStoragePatchCatalog.CapacityId,
                TradeStoragePatchCatalog.CompatibilityId,
                GameplayRulePatchCatalog.TradePortCountId,
                GameplayRulePatchCatalog.HeroHallRequirementsId
            }), StringComparer.Ordinal);
            candidateIds.UnionWith(catalog.Definitions.Where(definition =>
                GameplayRulePatchCatalog.IsCandidateId(definition.Id) || LogisticsFeatureRules.IsCandidateId(definition.Id)).Select(definition => definition.Id));
            if (normalizedCandidates.Keys.Any(id => !candidateIds.Contains(id)))
                throw new InvalidDataException("个人方案只接受已登记的EXE功能及其固定档位。");

            Dictionary<string, string> targets = new Dictionary<string, string>(StringComparer.Ordinal);
            List<ExecutablePatchRange> ranges = new List<ExecutablePatchRange>();
            List<string> labels = new List<string>();
            bool needsContainer = PeSectionService.HasContainerSection(input);
            foreach (KeyValuePair<string, bool> intent in normalizedToggles.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                ExecutablePatchDefinition definition = catalog.Find(intent.Key);
                RequireRetiredResourceRestoreOnly(definition, intent.Value ? "enabled" : "original");
                ExecutablePatchState state = inspection.StateFor(definition.Id);
                if (state != ExecutablePatchState.Original && state != ExecutablePatchState.Applied)
                    throw new InvalidDataException("EXE 当前状态不支持方案应用或恢复：" + definition.Id);
                needsContainer = needsContainer || intent.Value;
                string targetValue = definition.HasSelectableVariants
                    ? (intent.Value ? definition.DefaultVariantId : "original")
                    : (intent.Value ? "enabled" : "original");
                targets.Add(intent.Key, targetValue);
                labels.Add(definition.DisplayName + (intent.Value ? "开启" : "恢复"));
                if (definition.HasSelectableVariants)
                {
                    ExecutablePatchVariant variant = definition.FindVariant(targetValue);
                    if (variant == null) throw new InvalidDataException("EXE 功能默认档位未登记：" + definition.Id);
                    ranges.AddRange(variant.Ranges);
                }
                else ranges.AddRange(definition.Ranges);
            }
            foreach (KeyValuePair<string, string> intent in normalizedCandidates.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                ExecutablePatchDefinition definition = catalog.Find(intent.Key);
                RequireRetiredResourceRestoreOnly(definition, intent.Value);
                if (!definition.HasSelectableVariants && !definition.IsRecoveryOnly)
                    throw new InvalidDataException("候选固定档位功能没有已登记变体：" + intent.Key);
                ExecutablePatchVariant variant = definition.FindVariant(intent.Value);
                if (variant == null)
                    throw new InvalidDataException("未知 EXE 候选档位：" + intent.Key + "=" + intent.Value);
                ExecutablePatchState state = inspection.StateFor(definition.Id);
                if (state != ExecutablePatchState.Original && state != ExecutablePatchState.Applied)
                    throw new InvalidDataException("候选当前状态不支持切档或恢复：" + definition.Id);
                needsContainer = needsContainer || !String.Equals(intent.Value, "original", StringComparison.Ordinal);
                targets.Add(intent.Key, intent.Value);
                labels.Add(definition.DisplayName + "=" + intent.Value);
                ranges.AddRange(variant.Ranges);
            }

            byte[] output = ExecutableCompatibilityLayers.EntityEditableBytes(input);
            bool outputHasContainer = PeSectionService.HasContainerSection(output);
            if (needsContainer)
            {
                // Reuse the already strictly stripped snapshot; all outer layers are restored by the final plan.
                output = PeSectionService.EnsureContainerSection(output, catalog.Family);
                outputHasContainer = true;
            }
            MarketStock09Layout.NormalizeHistorical(ref output, catalog);
            foreach (KeyValuePair<string, bool> intent in normalizedToggles.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                ExecutablePatchDefinition definition = catalog.Find(intent.Key);
                if (definition.HasSelectableVariants)
                {
                    string targetVariant = intent.Value ? definition.DefaultVariantId : "original";
                    ExecutablePatchVariant variant = definition.FindVariant(targetVariant);
                    if (variant == null) throw new InvalidDataException("EXE 功能档位未登记：" + definition.Id);
                    if (!intent.Value && !outputHasContainer)
                        ApplyOriginalRangesWithoutContainer(output, variant.Ranges, true);
                    else ApplyDefinition(output, definition, targetVariant);
                }
                else if (!intent.Value && !outputHasContainer)
                    ApplyOriginalRangesWithoutContainer(output, definition.Ranges, false);
                else ApplyDefinition(output, definition, intent.Value);
            }
            foreach (KeyValuePair<string, string> intent in normalizedCandidates.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                ExecutablePatchDefinition definition = catalog.Find(intent.Key);
                if (String.Equals(intent.Value, "original", StringComparison.Ordinal) && !outputHasContainer)
                {
                    ExecutablePatchVariant original = definition.FindVariant(intent.Value);
                    if (original == null)
                        throw new InvalidDataException("EXE 功能没有登记原版档位：" + definition.Id);
                    ApplyOriginalRangesWithoutContainer(output, original.Ranges, true);
                }
                else ApplyDefinition(output, definition, intent.Value);
            }

            ExecutablePatchState aggregateState = inspection.PatchStates.Values.Any(state => state == ExecutablePatchState.Applied)
                ? ExecutablePatchState.Applied : ExecutablePatchState.Original;
            bool enablePatch = targets.Values.Any(value => !String.Equals(value, "original", StringComparison.Ordinal));
            pendingPlan = new ExecutablePatchPlan("profile-combined", "个人方案 EXE 组合",
                ranges, input, output, ModelEditService.Sha256(input), aggregateState,
                enablePatch, null, targets);
            pendingIntents.Clear();
            foreach (KeyValuePair<string, bool> intent in normalizedToggles) pendingIntents.Add(intent.Key, intent.Value);
            return pendingPlan;
        }

        private static void ApplyOriginalRangesWithoutContainer(byte[] output,
            IList<ExecutablePatchRange> ranges, bool writePatchedBytes)
        {
            foreach (ExecutablePatchRange range in ranges)
            {
                if (range.FileOffset >= output.Length) continue;
                if (range.FileOffset > output.Length - range.Length)
                    throw new InvalidDataException("原版 EXE 补丁范围从原件内部开始却跨过文件结尾；拒绝生成恢复计划。");
                byte[] bytes = writePatchedBytes ? range.PatchedBytes : range.OriginalBytes;
                Buffer.BlockCopy(bytes, 0, output, range.FileOffset, range.Length);
            }
        }

        public static ExecutablePatchInspection InspectBytes(byte[] bytes, ExecutablePatchCatalog catalog)
        {
            if (bytes == null) throw new ArgumentNullException("bytes");
            if (catalog == null) throw new ArgumentNullException("catalog");
            DummyFileOperations dummyFiles = new DummyFileOperations(bytes);
            DummyGameProcessInspector dummyInspector = new DummyGameProcessInspector();
            ExecutablePatchService service = new ExecutablePatchService(AppDomain.CurrentDomain.BaseDirectory, catalog, dummyFiles, dummyInspector);
            return service.InspectBytes(bytes);
        }

        public static ExecutablePatchPlan CreateCombinedPlan(byte[] input, ExecutablePatchCatalog catalog, IDictionary<string, string> targets)
        {
            if (input == null) throw new ArgumentNullException("input");
            if (catalog == null) throw new ArgumentNullException("catalog");
            if (targets == null || targets.Count == 0) throw new ArgumentException("目标档位不能为空。", "targets");

            Dictionary<string, string> normalizedTargets =
                ProductionPatchCandidateCatalog.ExpandLegacyOrdinaryTargetMap(ExecutableFeatureGroupRules.ExpandTargets(targets));

            if (ExecutableRegionRegistry.IsLegacyCodeCavePatched(input))
                throw new InvalidOperationException("检测到已废弃的旧版本代码洞补丁组合；无法创建新计划。");

            ExecutablePatchInspection inspection = InspectBytes(input, catalog);
            if (!inspection.SupportedVersion || inspection.PatchStates.Values.Any(state =>
                state != ExecutablePatchState.Original && state != ExecutablePatchState.Applied))
                throw new InvalidDataException("未登记版本、未知字节、部分或冲突状态不能生成候选计划。");

            RetiredMarketPatchCatalog.NormalizeTargets(normalizedTargets);
            // Canonicalize the accepted boolean aliases before shared dependencies
            // infer whether a feature remains active. Otherwise "false"/"disabled"
            // restore the parameter while incorrectly retaining its component.
            foreach (string id in normalizedTargets.Keys.ToArray())
            {
                ExecutablePatchDefinition definition = catalog.Find(id);
                string variantId = normalizedTargets[id];
                RequireRetiredResourceRestoreOnly(definition, variantId);
                if (variantId == "disabled" || variantId == "false") variantId = "original";
                else if (variantId == "true" ||
                    (variantId == "enabled" && definition.FindVariant(variantId) == null))
                    variantId = definition.DefaultVariantId;
                if (definition.FindVariant(variantId) == null &&
                    !(variantId == "original" && !definition.HasSelectableVariants))
                    throw new ArgumentException("未知档位：" + id + "=" + normalizedTargets[id]);
                normalizedTargets[id] = variantId;
            }
            TradeStoragePatchCatalog.CompleteTargets(normalizedTargets, inspection);
            BatchBComponentRules.CompleteTargets(normalizedTargets, inspection);
            LogisticsFeatureRules.CompleteTargets(normalizedTargets, inspection);
            byte[] output = PeSectionService.EnsureContainerSection(ExecutableCompatibilityLayers.EntityEditableBytes(input), catalog.Family);
            MarketStock09Layout.NormalizeHistorical(ref output, catalog);

            List<ExecutablePatchRange> changedRanges = new List<ExecutablePatchRange>();
            foreach (KeyValuePair<string, string> target in normalizedTargets)
            {
                ExecutablePatchDefinition def = catalog.Find(target.Key);
                ExecutablePatchVariant variant = def.FindVariant(target.Value);
                if (variant == null)
                {
                    if (String.Equals(target.Value, "original", StringComparison.Ordinal) ||
                        String.Equals(target.Value, "disabled", StringComparison.Ordinal) ||
                        String.Equals(target.Value, "false", StringComparison.Ordinal))
                    {
                        ApplyDefinition(output, def, false);
                        changedRanges.AddRange(def.Ranges.Select(r => ExecutablePatchRange.Create(r.FileOffset, r.OriginalBytes, r.OriginalBytes)));
                        continue;
                    }
                    if (String.Equals(target.Value, "enabled", StringComparison.Ordinal) ||
                        String.Equals(target.Value, "true", StringComparison.Ordinal))
                    {
                        ApplyDefinition(output, def, true);
                        changedRanges.AddRange(def.Ranges);
                        continue;
                    }
                    throw new ArgumentException("未知档位：" + target.Key + "=" + target.Value);
                }
                ApplyDefinition(output, def, target.Value);
                changedRanges.AddRange(variant.Ranges);
            }

            return new ExecutablePatchPlan("combined-candidate-plan", "组合候选计划", changedRanges,
                input, output, ModelEditService.Sha256(input), inspection.PatchStates.Values.Any(state => state == ExecutablePatchState.Applied) ? ExecutablePatchState.Applied : ExecutablePatchState.Original, true, null, normalizedTargets);
        }

        public void DiscardDraft()
        {
            pendingPlan = null;
            pendingIntents.Clear();
        }

        internal bool ReconcileObservedExecutable(string currentFingerprint)
        {
            if (pendingPlan == null) return false;
            if (String.Equals(pendingPlan.InputFingerprint, currentFingerprint,
                StringComparison.OrdinalIgnoreCase)) return true;
            DiscardDraft();
            return false;
        }

        internal void AcceptManagedRestore()
        {
            DiscardDraft();

        }

        public ExecutablePatchOperationResult ApplyPendingPlan()
        {
            using (GameTransactionLock.Acquire(targetDirectory))
                return ApplyPendingPlanCore();
        }

        private ExecutablePatchOperationResult ApplyPendingPlanCore()
        {
            if (pendingPlan == null) throw new InvalidOperationException("请先生成 EXE 预览。");
            EnsureSafeExecutablePath();
            ExecutablePatchPlan plan = pendingPlan;
            if (gameProcesses.IsRunning(executablePath))
            {
                return new ExecutablePatchOperationResult(false, true,
                    "目标游戏正在运行或进程路径无法核验；没有写入 EXE。", ModelEditService.Sha256(files.ReadAllBytes(executablePath)));
            }
            byte[] current = files.ReadAllBytes(executablePath);
            string currentFingerprint = ModelEditService.Sha256(current);
            if (!String.Equals(currentFingerprint, plan.InputFingerprint, StringComparison.OrdinalIgnoreCase))
            {
                DiscardDraft();
                return new ExecutablePatchOperationResult(false, false,
                    "EXE 在预览后发生变化；已丢弃过期计划，没有写入。", currentFingerprint);
            }
            if (String.Equals(plan.InputFingerprint, plan.OutputFingerprint, StringComparison.OrdinalIgnoreCase))
            {
                DiscardDraft();
                return new ExecutablePatchOperationResult(true, true,
                    "目标已经处于请求状态；没有文件差异。", currentFingerprint);
            }
            ExecutablePatchOperationResult result = Commit(plan.InputBytes, plan.OutputBytes,
                plan.InputFingerprint, plan.OutputFingerprint, plan.EnablePatch ? "apply" : "restore-feature");
            if (result.Succeeded)
            {
                DiscardDraft();
            }

            return result;
        }

        public ExecutablePatchOperationResult ExportPendingPlan(string destinationFile)
        {
            if (pendingPlan == null) throw new InvalidOperationException("请先生成 EXE 预览。");
            EnsureSafeExecutablePath();
            ExecutablePatchPlan plan = pendingPlan;
            string currentFingerprint = ModelEditService.Sha256(files.ReadAllBytes(executablePath));
            if (!String.Equals(currentFingerprint, plan.InputFingerprint, StringComparison.OrdinalIgnoreCase))
            {
                DiscardDraft();
                return new ExecutablePatchOperationResult(false, false,
                    "EXE 在预览后发生变化；已丢弃过期计划，没有导出。", currentFingerprint);
            }
            string destination = Path.GetFullPath(destinationFile);
            if (IsWithinDirectory(destination, targetDirectory)) throw new InvalidOperationException("EXE 导出路径不能位于目标游戏目录中。");
            string destinationDirectory = Path.GetDirectoryName(destination);
            if (HasReparsePointInPath(destinationDirectory))
                throw new InvalidOperationException("EXE 导出目录路径包含 junction 或符号链接；请选择普通目录，避免写入游戏目录。");
            string manifestPath = Path.Combine(Path.GetDirectoryName(destination), "ZeusTweaker-exe-export-manifest.json");
            if (HasReparsePointInPath(destination) || HasReparsePointInPath(manifestPath))
                throw new InvalidOperationException("EXE 导出文件或清单路径包含符号链接；请选择普通文件路径。");
            if (files.FileExists(destination) || files.FileExists(manifestPath)) throw new IOException("导出文件或清单已存在；请选择新的空目录或文件名。");
            files.CreateDirectory(destinationDirectory);
            try
            {
                if (HasReparsePointInPath(destinationDirectory) || HasReparsePointInPath(destination) || HasReparsePointInPath(manifestPath))
                    throw new IOException("导出目录在写入期间变成了 junction 或符号链接。");
                files.WriteAllBytes(destination, plan.OutputBytes);
                if (HasReparsePointInPath(destinationDirectory) || HasReparsePointInPath(destination) || HasReparsePointInPath(manifestPath))
                    throw new IOException("导出目录在写入期间变成了 junction 或符号链接。");
                if (!String.Equals(ModelEditService.Sha256(files.ReadAllBytes(destination)), plan.OutputFingerprint, StringComparison.OrdinalIgnoreCase))
                {
                    throw new IOException("EXE 导出指纹校验失败。");
                }
                Dictionary<string, object> manifest = CreateManifest(plan, "export");
                files.WriteAllText(manifestPath, new JavaScriptSerializer().Serialize(manifest));
            }
            catch (Exception error)
            {
                List<string> leftovers = new List<string>();
                DeleteExportArtifact(destination, leftovers);
                DeleteExportArtifact(manifestPath, leftovers);
                string cleanupMessage = leftovers.Count == 0
                    ? "已清理不完整导出。"
                    : "清理不完整导出失败，残留文件请手动处理：" + String.Join("；", leftovers.ToArray());
                return new ExecutablePatchOperationResult(false, true,
                    "EXE 导出失败；" + cleanupMessage + "游戏目标未改变。原因：" + error.Message, currentFingerprint);
            }
            return new ExecutablePatchOperationResult(true, true,
                "已导出 EXE 与适配清单；游戏目录未改变。", currentFingerprint);
        }

        private ExecutablePatchOperationResult Commit(byte[] before, byte[] after, string beforeFingerprint,
            string afterFingerprint, string operation)
        {
            using (GameTransactionLock.Acquire(targetDirectory))
                return CommitUnderLock(before, after, beforeFingerprint, afterFingerprint, operation);
        }

        private ExecutablePatchOperationResult CommitUnderLock(byte[] before, byte[] after, string beforeFingerprint,
            string afterFingerprint, string operation)
        {
            EnsureSafeExecutablePath();
            GameFileTransactionResult result = new GameFileTransaction(targetDirectory, files, gameProcesses)
                .ApplyAtomically(operation, new[] { new GameFileChangeSnapshot("Zeus.exe", before, after) });
            return new ExecutablePatchOperationResult(result.Succeeded, result.TargetMatchesExpectedState,
                result.Message, TryFingerprint(executablePath));
        }

        private static void RequireRetiredResourceRestoreOnly(ExecutablePatchDefinition definition, string target)
        {
            if (definition.Id == ResourceRequestPatchCatalog.GlobalResourceUnlockId &&
                target != "original" && target != "false" && target != "disabled")
                throw new InvalidDataException("方案包含已移除的仓储货物解锁功能；仅可恢复原版，不能重新启用。");
        }

        private static void ApplyDefinition(byte[] output, ExecutablePatchDefinition definition, bool enablePatch)
        {
            ApplyRanges(output, definition.Ranges, enablePatch);
        }

        private static void ApplyDefinition(byte[] output, ExecutablePatchDefinition definition, string variantId)
        {
            ExecutablePatchVariant variant = definition.FindVariant(variantId);
            if (variant == null) throw new KeyNotFoundException("未知 EXE 补丁档位：" + variantId);
            ApplyRanges(output, variant.Ranges, true);
        }

        private static void ApplyRanges(byte[] output, IList<ExecutablePatchRange> ranges, bool enablePatch)
        {
            foreach (ExecutablePatchRange range in ranges)
            {
                byte[] bytes = enablePatch ? range.PatchedBytes : range.OriginalBytes;
                Buffer.BlockCopy(bytes, 0, output, range.FileOffset, bytes.Length);
            }
        }

        internal ExecutablePatchInspection InspectBytes(byte[] current)
        {
            ExecutablePatchInspection direct;
            try { direct = InspectKnownResolutionBytes(current, current); }
            catch (Exception error)
            {
                if (!(error is InvalidDataException) && !(error is ArgumentException) && !(error is OverflowException)) throw;
                Dictionary<string, ExecutablePatchState> unknown = catalog.Definitions.ToDictionary(
                    item => item.Id, item => ExecutablePatchState.UnknownVersion, StringComparer.Ordinal);
                return new ExecutablePatchInspection(executablePath, ModelEditService.Sha256(current), false,
                    "EXE 结构或容器核验失败：" + error.Message, unknown);
            }
            if (direct.SupportedVersion || resolutionCandidates == null) return direct;
            try
            {
                byte[] withoutResolution = resolutionCandidates.CreateFromCurrent(current, "original", catalog);
                return InspectKnownResolutionBytes(withoutResolution, current);
            }
            catch (InvalidDataException) { return direct; }
        }

        private ExecutablePatchInspection InspectKnownResolutionBytes(byte[] stateBytes, byte[] actualBytes)
        {
            stateBytes = ExecutableCompatibilityLayers.StripAll(stateBytes).BaseBytes;
            Dictionary<string, ExecutablePatchState> states = new Dictionary<string, ExecutablePatchState>(StringComparer.Ordinal);
            Dictionary<string, string> variants = new Dictionary<string, string>(StringComparer.Ordinal);
            Dictionary<string, ExecutablePatchState> localStates = new Dictionary<string, ExecutablePatchState>(StringComparer.Ordinal);
            Dictionary<string, string> localVariants = new Dictionary<string, string>(StringComparer.Ordinal);
            List<string> historicalLayouts = new List<string>();

            if (ExecutableRegionRegistry.IsLegacyCodeCavePatched(actualBytes))
            {
                foreach (ExecutablePatchDefinition definition in catalog.Definitions)
                {
                    states[definition.Id] = ExecutablePatchState.Conflict;
                    localStates[definition.Id] = ExecutablePatchState.Conflict;
                }
                return new ExecutablePatchInspection(executablePath, ModelEditService.Sha256(actualBytes), false,
                    "检测到已废弃的旧代码洞补丁组合；修改器已升级为独立 PE 容器节，旧代码洞已拒绝写入。请使用未修改的原版 Zeus.exe 或恢复原版。",
                    states, variants, localStates, localVariants);
            }

            bool hasContainer = PeSectionService.HasContainerSection(stateBytes);
            if (!hasContainer)
            {
                string rawFingerprint = ModelEditService.Sha256(stateBytes);
                if (MatchesRegisteredBaseline(rawFingerprint))
                {
                    foreach (ExecutablePatchDefinition definition in catalog.Definitions)
                    {
                        states[definition.Id] = ExecutablePatchState.Original;
                        localStates[definition.Id] = ExecutablePatchState.Original;
                        ExecutablePatchVariant original = definition.FindVariant("original");
                        if (original != null)
                        {
                            variants[definition.Id] = original.Id;
                            localVariants[definition.Id] = original.Id;
                        }
                    }
                    return new ExecutablePatchInspection(executablePath, ModelEditService.Sha256(actualBytes), true,
                        "EXE 与已登记基准一致；尚未添加修改器专用容器节。", states, variants, localStates, localVariants);
                }

                // In-place legacy sanctuary/horse states need no cave migration.
                // Mount a zero container only in memory, then use the same strict
                // variant matching and full normalized baseline verification.
                byte[] mounted = PeSectionService.EnsureContainerSection(stateBytes, catalog.Family);
                return InspectKnownResolutionBytes(mounted, actualBytes);
            }

            // Container section is present
            PeImageInfo info;
            try
            {
                info = PeSectionService.Parse(stateBytes);
                PeSectionService.ValidateContainerSection(info, info.ContainerSection, catalog.Family);
            }
            catch (Exception ex)
            {
                foreach (ExecutablePatchDefinition item in catalog.Definitions) states[item.Id] = ExecutablePatchState.UnknownVersion;
                return new ExecutablePatchInspection(executablePath, ModelEditService.Sha256(actualBytes), false,
                    "修改器专用容器节校验失败：" + ex.Message, states, variants, localStates, localVariants);
            }

            if (PeSectionService.HasUnknownContainerBytes(stateBytes, info.ContainerSection, TradeStoragePatchCatalog.CodeEnd))
            {
                foreach (ExecutablePatchDefinition item in catalog.Definitions) states[item.Id] = ExecutablePatchState.UnknownVersion;
                return new ExecutablePatchInspection(executablePath, ModelEditService.Sha256(actualBytes), false,
                    "修改器专用容器未分配区域存在未知非零字节；已阻止识别。", states, variants, localStates, localVariants);
            }

            // Validate the physical old layout first, then treat absent new ranges as
            // original zero bytes in memory. Keep actualBytes for CAS and fingerprint.
            ManagedFrameState.ValidateExecutableState(stateBytes, info);
            stateBytes = PeSectionService.EnsureContainerSection(stateBytes, catalog.Family);

            if(MarketStock09Layout.NormalizeHistorical(ref stateBytes,catalog)) {
                historicalLayouts.Add(RetiredMarketPatchCatalog.StockId);
                historicalLayouts.Add(RetiredMarketPatchCatalog.CargoId);
            }
            if(WalkerSelectionMigration.NormalizeHistorical(ref stateBytes,catalog))
                historicalLayouts.Add(WalkerSpeedPatchCatalog.ComponentId);
            byte[] normalized = (byte[])stateBytes.Clone();
            foreach (ExecutablePatchDefinition definition in catalog.Definitions)
            {
                bool completeRange = true;
                foreach (ExecutablePatchRange range in definition.Ranges)
                {
                    if (range.FileOffset > stateBytes.Length - range.OriginalBytes.Length)
                    {
                        completeRange = false;
                        break;
                    }
                }
                if (!completeRange)
                {
                    localStates[definition.Id] = ExecutablePatchState.UnknownVersion;
                    continue;
                }
                string localVariant;
                bool historicalLayout;
                localStates[definition.Id] = ClassifyPatch(stateBytes, definition, out localVariant, out historicalLayout);
                if (historicalLayout) historicalLayouts.Add(definition.Id);
                if (localVariant != null) localVariants[definition.Id] = localVariant;
                foreach (ExecutablePatchRange range in definition.Ranges)
                    Buffer.BlockCopy(range.OriginalBytes, 0, normalized, range.FileOffset, range.OriginalBytes.Length);
            }

            if (localStates.Values.Any(state => state == ExecutablePatchState.UnknownVersion))
            {
                foreach (ExecutablePatchDefinition item in catalog.Definitions) states[item.Id] = ExecutablePatchState.UnknownVersion;
                return new ExecutablePatchInspection(executablePath, ModelEditService.Sha256(actualBytes), false,
                    "EXE 长度不足以包含已登记的补丁区间。", states, variants, localStates, localVariants);
            }

            byte[] stripped = PeSectionService.StripContainerSection(normalized);
            string strippedFingerprint = ModelEditService.Sha256(stripped);
            if (!MatchesRegisteredBaseline(strippedFingerprint))
            {
                foreach (ExecutablePatchDefinition definition in catalog.Definitions) states[definition.Id] = ExecutablePatchState.UnknownVersion;
                return new ExecutablePatchInspection(executablePath, ModelEditService.Sha256(actualBytes), false,
                    "EXE 剥除修改器容器节后与已登记基准不匹配；只允许检测。", states, variants,
                    localStates, localVariants);
            }

            foreach (ExecutablePatchDefinition definition in catalog.Definitions)
                states[definition.Id] = localStates[definition.Id];

            string dependencyReason = null;
            bool unsupportedLegacyInputs = historicalLayouts.Contains(IndustrySupplyPatchCatalog.DispatchComponentId) &&
                !IndustrySupplyPatchCatalog.IsLegacyDispatchCompatible(states, stateBytes, catalog.Family);
            if (unsupportedLegacyInputs || !BatchBComponentRules.IsConsistent(states, out dependencyReason))
            {
                foreach (string id in BatchBComponentRules.Dependencies.Keys)
                    states[id] = ExecutablePatchState.Conflict;
                return new ExecutablePatchInspection(executablePath, ModelEditService.Sha256(actualBytes), false,
                    unsupportedLegacyInputs ? "旧产业调度器不支持新版原料参数；组合状态不完整，已阻止识别。" : dependencyReason,
                    states, localVariants, localStates, localVariants);
            }

            ExecutablePatchState capacityState, compatibilityState;
            if (states.TryGetValue(TradeStoragePatchCatalog.CapacityId, out capacityState) &&
                capacityState == ExecutablePatchState.Applied &&
                (!states.TryGetValue(TradeStoragePatchCatalog.CompatibilityId, out compatibilityState) ||
                 compatibilityState != ExecutablePatchState.Applied))
            {
                states[TradeStoragePatchCatalog.CapacityId] = ExecutablePatchState.Conflict;
                return new ExecutablePatchInspection(executablePath, ModelEditService.Sha256(actualBytes), false,
                    "贸易设施扩容缺少已登记库存兼容代码；已阻止识别和写入。", states, localVariants, localStates, localVariants);
            }

            const string marketCargoId = "market-assistant-load-compatibility";
            ExecutablePatchState repairState;
            bool chariotRepair=states.TryGetValue(RetiredMarketPatchCatalog.ChariotId,out repairState) && repairState==ExecutablePatchState.Applied;
            ExecutablePatchState marketState, cargoState;
            if (states.TryGetValue(RetiredMarketPatchCatalog.StockId, out marketState) &&
                marketState == ExecutablePatchState.Applied)
            {
                bool legacyStock = FrozenMarketRecovery.IsEarlyStockLayout(stateBytes, catalog.Family);
                bool originalCargo = states.TryGetValue(marketCargoId, out cargoState) &&
                    cargoState == ExecutablePatchState.Original;
                string marketTier, cargoTier;
                bool matchingCargo = states.TryGetValue(marketCargoId, out cargoState) &&
                    cargoState == ExecutablePatchState.Applied &&
                    localVariants.TryGetValue(RetiredMarketPatchCatalog.StockId, out marketTier) &&
                    localVariants.TryGetValue(marketCargoId, out cargoTier) &&
                    (marketTier == cargoTier || marketTier==RetiredMarketPatchCatalog.RepairVariant && cargoTier==RetiredMarketPatchCatalog.StandaloneVariant);
                if (!matchingCargo && !(legacyStock && originalCargo))
                {
                    states[RetiredMarketPatchCatalog.StockId] = ExecutablePatchState.Conflict;
                    return new ExecutablePatchInspection(executablePath, ModelEditService.Sha256(actualBytes), false,
                        "市场备货档位与助手实载组件不一致；已阻止识别和写入。", states, localVariants, localStates, localVariants);
                }
            }
            else if (marketState == ExecutablePatchState.Original &&
                states.TryGetValue(marketCargoId, out cargoState) && cargoState == ExecutablePatchState.Applied)
            {
                string cargoTier;
                if (!localVariants.TryGetValue(marketCargoId, out cargoTier) || (cargoTier != "1" && !(cargoTier==RetiredMarketPatchCatalog.StandaloneVariant &&
                    chariotRepair)))
                {
                    states[marketCargoId] = ExecutablePatchState.Conflict;
                    return new ExecutablePatchInspection(executablePath, ModelEditService.Sha256(actualBytes), false,
                        "市场倍率已关闭但新助手载量仍被放大；已阻止识别和写入。", states, localVariants, localStates, localVariants);
                }
            }

            if (chariotRepair && marketState==ExecutablePatchState.Original &&
                (states[marketCargoId]!=ExecutablePatchState.Applied || localVariants[marketCargoId]!=RetiredMarketPatchCatalog.StandaloneVariant))
            {
                states[RetiredMarketPatchCatalog.ChariotId]=ExecutablePatchState.Conflict;
                return new ExecutablePatchInspection(executablePath,ModelEditService.Sha256(actualBytes),false,
                    "战车采购修复缺少已登记的原版数量组件；已阻止写入。",states,localVariants,localStates,localVariants);
            }
            // Physical T191 states remain separately reported. Present the
            // old independent-on/original-stock combination as the new tier,
            // and mark it for exact migration on the next write.
            variants=new Dictionary<string,string>(localVariants,StringComparer.Ordinal);
            if(chariotRepair && marketState==ExecutablePatchState.Original){
                states[RetiredMarketPatchCatalog.StockId]=ExecutablePatchState.Applied;
                variants[RetiredMarketPatchCatalog.StockId]=RetiredMarketPatchCatalog.RepairVariant;
                historicalLayouts.Add(RetiredMarketPatchCatalog.StockId);
            }
            if(chariotRepair && marketState==ExecutablePatchState.Applied &&
                (localVariants[RetiredMarketPatchCatalog.StockId]==RetiredMarketPatchCatalog.RepairVariant || MarketStockGeneration3.IsCurrent(localVariants[RetiredMarketPatchCatalog.StockId])))
                return new ExecutablePatchInspection(executablePath,ModelEditService.Sha256(actualBytes),false,
                    "新采购修复档含旧独立标记；组合未登记，已阻止写入。",states,variants,localStates,localVariants);
            return new ExecutablePatchInspection(executablePath, ModelEditService.Sha256(actualBytes), true,
                "EXE 与已登记基准一致；各功能区间已单独核验（已挂载修改器专用节）。", states, variants,
                localStates, localVariants, historicalLayouts);
        }

        private bool MatchesRegisteredBaseline(string fingerprint)
        {
            if (String.Equals(fingerprint, catalog.BaselineExecutableSha256, StringComparison.OrdinalIgnoreCase)) return true;
            GameVersionIdentity identity = GameVersionIdentityCatalog.LoadEmbedded().Find(fingerprint);
            return identity != null && identity.Family == catalog.Family &&
                (identity.Family == GameVersionFamily.EngGog || identity.Family == GameVersionFamily.ChineseCompact);
        }

        private static ExecutablePatchState ClassifyPatch(byte[] current, ExecutablePatchDefinition definition,
            out string currentVariantId, out bool historicalLayout)
        {
            currentVariantId = null;
            historicalLayout = false;
            bool matchesOriginal = true;
            foreach (ExecutablePatchRange range in definition.Ranges)
            {
                for (int i = 0; i < range.OriginalBytes.Length; i++)
                {
                    if (current[range.FileOffset + i] != range.OriginalBytes[i]) matchesOriginal = false;
                }
            }
            if (matchesOriginal)
            {
                ExecutablePatchVariant original = definition.FindVariant("original");
                if (original != null) currentVariantId = original.Id;
                return ExecutablePatchState.Original;
            }

            foreach (ExecutablePatchVariant variant in definition.RecognitionVariants)
            {
                bool matchesVariant = true;
                foreach (ExecutablePatchRange range in variant.Ranges)
                {
                    for (int i = 0; i < range.PatchedBytes.Length; i++)
                    {
                        if (current[range.FileOffset + i] != range.PatchedBytes[i])
                        {
                            matchesVariant = false;
                            break;
                        }
                    }
                    if (!matchesVariant) break;
                }
                if (matchesVariant)
                {
                    currentVariantId = variant.Id;
                    historicalLayout = definition.LegacyRecognitionVariants.Contains(variant);
                    return ExecutablePatchState.Applied;
                }
            }

            foreach (ExecutablePatchRange range in definition.Ranges)
            {
                for (int i = 0; i < range.OriginalBytes.Length; i++)
                {
                    byte value = current[range.FileOffset + i];
                    bool allowed = value == range.OriginalBytes[i];
                    foreach (ExecutablePatchVariant variant in definition.RecognitionVariants)
                    {
                        if (value == variant.Ranges.First(item => item.FileOffset == range.FileOffset).PatchedBytes[i])
                        {
                            allowed = true;
                            break;
                        }
                    }
                    if (!allowed) return ExecutablePatchState.Conflict;
                }
            }
            return ExecutablePatchState.PartiallyApplied;
        }

        private void ValidateCatalog()
        {
            if (String.IsNullOrWhiteSpace(catalog.Edition) || String.IsNullOrEmpty(catalog.BaselineExecutableSha256) ||
                catalog.BaselineExecutableSha256.Length != 64 || catalog.Definitions.Count == 0)
            {
                throw new InvalidDataException("EXE 补丁目录缺少版本指纹或功能定义。");
            }
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            List<ExecutablePatchRange> allRanges = new List<ExecutablePatchRange>();
            foreach (ExecutablePatchDefinition definition in catalog.Definitions)
            {
                if (!ids.Add(definition.Id)) throw new InvalidDataException("EXE 补丁功能 ID 重复。");
                allRanges.AddRange(definition.Ranges);
            }
            allRanges.Sort(delegate(ExecutablePatchRange left, ExecutablePatchRange right)
            {
                return left.FileOffset.CompareTo(right.FileOffset);
            });
            int end = -1;
            foreach (ExecutablePatchRange range in allRanges)
            {
                if (range.FileOffset < end) throw new InvalidDataException("EXE 补丁占用区间重复或重叠。");
                end = range.FileOffset + range.OriginalBytes.Length;
            }
        }

        private Dictionary<string, object> CreateManifest(ExecutablePatchPlan plan, string operation)
        {
            Dictionary<string, object> manifest = new Dictionary<string, object>();
            manifest["schema_version"] = 1;
            manifest["operation"] = operation;
            manifest["edition"] = catalog.Edition;
            manifest["baseline_executable_sha256"] = catalog.BaselineExecutableSha256;
            manifest["input_sha256"] = plan.InputFingerprint;
            manifest["output_sha256"] = plan.OutputFingerprint;
            manifest["patch_id"] = plan.Id;
            manifest["patch_name"] = plan.DisplayName;
            manifest["feature_enabled"] = plan.EnablePatch;
            if (plan.TargetVariants.Count > 0)
                manifest["target_variants"] = new Dictionary<string, string>(plan.TargetVariants, StringComparer.Ordinal);
            List<Dictionary<string, object>> ranges = new List<Dictionary<string, object>>();
            foreach (ExecutablePatchDefinition definition in catalog.Definitions)
            {
                foreach (ExecutablePatchRange range in definition.Ranges)
                {
                    bool changed = false;
                    for (int i = 0; i < range.OriginalBytes.Length; i++)
                    {
                        int offset = range.FileOffset + i;
                        byte inByte = (plan.InputBytes != null && offset < plan.InputBytes.Length) ? plan.InputBytes[offset] : (byte)0;
                        byte outByte = (plan.OutputBytes != null && offset < plan.OutputBytes.Length) ? plan.OutputBytes[offset] : (byte)0;
                        if (plan.InputBytes == null || plan.OutputBytes == null || offset >= plan.InputBytes.Length || offset >= plan.OutputBytes.Length || inByte != outByte)
                        {
                            changed = true;
                            break;
                        }
                    }
                    if (!changed) continue;
                    Dictionary<string, object> changedRange = new Dictionary<string, object>();
                    changedRange["id"] = definition.Id;
                    changedRange["offset"] = "0x" + range.FileOffset.ToString("X", CultureInfo.InvariantCulture);
                    changedRange["length"] = range.OriginalBytes.Length;
                    ranges.Add(changedRange);
                }
            }
            manifest["changed_ranges"] = ranges;
            return manifest;
        }



        private string TryFingerprint(string path)
        {
            try { return ModelEditService.Sha256(files.ReadAllBytes(path)); }
            catch { return "无法读取"; }
        }

        private static bool IsWithinDirectory(string path, string directory)
        {
            string root = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }

        private void DeleteExportArtifact(string path, List<string> leftovers)
        {
            try { if (files.FileExists(path)) files.DeleteFile(path); }
            catch { }
            try
            {
                if (files.FileExists(path)) leftovers.Add(path);
            }
            catch { leftovers.Add(path + "（状态无法确认）"); }
        }

        internal static bool HasReparsePointInPath(string path)
        {
            string current = Path.GetFullPath(path);
            while (!String.IsNullOrEmpty(current))
            {
                try
                {
                    if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return true;
                }
                catch (FileNotFoundException) { }
                catch (DirectoryNotFoundException) { }
                catch (Exception error)
                {
                    throw new IOException("无法确认路径是否包含 junction 或符号链接：" + current, error);
                }
                string trimmed = current.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                string parent = Path.GetDirectoryName(trimmed);
                if (String.IsNullOrEmpty(parent) || String.Equals(parent, current, StringComparison.OrdinalIgnoreCase)) break;
                current = parent;
            }
            return false;
        }

        private void EnsureSafeExecutablePath()
        {
            if (HasReparsePointInPath(executablePath))
            {
                throw new InvalidDataException("Zeus.exe 路径包含 junction 或符号链接；为避免修改路径外文件，EXE 功能保持禁用。");
            }
        }

        private sealed class DummyFileOperations : IModelFileOperations
        {
            private readonly byte[] bytes;
            public DummyFileOperations(byte[] bytes) { this.bytes = bytes; }
            public bool FileExists(string path) { return true; }
            public byte[] ReadAllBytes(string path) { return (byte[])bytes.Clone(); }
            public string ReadAllText(string path) { return String.Empty; }
            public void WriteAllBytes(string path, byte[] data) { }
            public void WriteAllText(string path, string contents) { }
            public void CopyFile(string source, string destination, bool overwrite) { }
            public void DeleteFile(string path) { }
            public void CreateDirectory(string path) { }
            public bool ReplaceContentsIfUnchanged(string targetPath, string expectedSha256, string stagingPath, byte[] expectedBytes) { return true; }
        }

        private sealed class DummyGameProcessInspector : IGameProcessInspector
        {
            public bool IsRunning(string executablePath) { return false; }
        }
    }
}
