using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.IO;
using System.Web.Script.Serialization;

namespace ZeusTweaker
{
    public enum GameVersionFamily
    {
        Unknown = 0,
        EngGog = 1,
        ChineseCompact = 2,
        ChineseB042 = 3,
        OfficialChinese = 4
    }

    public sealed class GameVersionIdentity
    {
        public string Sha256 { get; private set; }
        public long FileBytes { get; private set; }
        public GameVersionFamily Family { get; private set; }
        public string Edition { get; private set; }
        public string Language { get; private set; }
        public string Resolution { get; private set; }
        public bool AnimationFrameFix { get; private set; }
        public bool Fps60 { get; private set; }
        public bool UncappedFrameRate { get; private set; }
        public bool TextBoundsFix { get; private set; }
        public bool SupportsModelEditing { get; private set; }
        public bool SupportsPoseidonExpansion { get; private set; }
        public string ModelCompatibilityStatus { get; private set; }
        public string ExePatchCompatibilityStatus { get; private set; }
        public string ManifestKey { get; private set; }
        public string ManifestSource { get; private set; }
        public string ManifestSourceSha256 { get; private set; }
        public string BuildVerificationSha256 { get; private set; }
        public string BaselineSha256 { get; private set; }

        public GameVersionIdentity(string sha256, long fileBytes, GameVersionFamily family,
            string edition, string language, string resolution, bool animationFrameFix,
            bool supportsModelEditing, bool supportsPoseidonExpansion,
            string modelCompatibilityStatus, string exePatchCompatibilityStatus,
            string manifestKey, string manifestSource, string manifestSourceSha256,
            string buildVerificationSha256, string baselineSha256 = null,
            bool fps60 = false, bool textBoundsFix = false, bool uncappedFrameRate = false)
        {
            Sha256 = (sha256 ?? String.Empty).ToLowerInvariant();
            BaselineSha256 = String.IsNullOrEmpty(baselineSha256) ? Sha256 : baselineSha256.ToLowerInvariant();
            FileBytes = fileBytes;
            Family = family;
            Edition = edition ?? String.Empty;
            Language = language ?? String.Empty;
            Resolution = resolution ?? "original";
            AnimationFrameFix = animationFrameFix;
            Fps60 = fps60;
            UncappedFrameRate = uncappedFrameRate;
            TextBoundsFix = textBoundsFix;
            SupportsModelEditing = supportsModelEditing;
            SupportsPoseidonExpansion = supportsPoseidonExpansion;
            ModelCompatibilityStatus = modelCompatibilityStatus ?? String.Empty;
            ExePatchCompatibilityStatus = exePatchCompatibilityStatus ?? String.Empty;
            ManifestKey = manifestKey ?? String.Empty;
            ManifestSource = manifestSource ?? String.Empty;
            ManifestSourceSha256 = manifestSourceSha256 ?? String.Empty;
            BuildVerificationSha256 = buildVerificationSha256 ?? String.Empty;
        }

        public static GameVersionIdentity CreateUnknown(string sha256, long fileBytes)
        {
            return new GameVersionIdentity(
                sha256,
                fileBytes,
                GameVersionFamily.Unknown,
                "未知版本（指纹未识别）",
                "Unknown",
                "unknown",
                false,
                false,
                false,
                "未知版本身份；仅只读诊断，禁止修改 Model",
                "未知版本；仅只读诊断，禁止写入",
                "unknown",
                "unknown",
                String.Empty,
                String.Empty,
                null
            );
        }

        internal static GameVersionIdentity CreateEngGogPatched(string sha256, long fileBytes,
            string manifestSourceSha256, string buildVerificationSha256, string baselineSha256 = null,
            string resolution = "original", bool animationFrameFix = false)
        {
            return new GameVersionIdentity(
                sha256,
                fileBytes,
                GameVersionFamily.EngGog,
                "Zeus and Poseidon ENG GOG（已应用修改器专用容器补丁）",
                "English",
                resolution,
                animationFrameFix,
                true,
                true,
                "支持五难度 Model 数值修改（ENG GOG 基准及已登记修改器补丁）",
                "ENG GOG 已登记修改器专用容器补丁",
                "eng_gog_patched",
                "tweaker_normalized",
                manifestSourceSha256,
                buildVerificationSha256,
                String.IsNullOrEmpty(baselineSha256) ? ExecutablePatchCatalog.EngGogBaselineSha256 : baselineSha256
            );
        }

        internal static GameVersionIdentity CreateChineseCompactPatched(string sha256, long fileBytes,
            string resolution, bool animationFrameFix, string manifestSourceSha256, string buildVerificationSha256,
            string baselineSha256)
        {
            return new GameVersionIdentity(
                sha256,
                fileBytes,
                GameVersionFamily.ChineseCompact,
                "Zeus and Poseidon 波塞冬汉化版（已应用修改器专用容器补丁）",
                "Chinese",
                resolution ?? "original",
                animationFrameFix,
                true,
                true,
                "支持五难度 Model 数值修改（波塞冬汉化 compact 基准及已登记修改器补丁）",
                "波塞冬汉化 compact 已登记修改器补丁（T22 两工具恢复适配待进行）",
                "chinese_compact_patched",
                "tweaker_normalized",
                manifestSourceSha256,
                buildVerificationSha256,
                baselineSha256
            );
        }
    }

    public sealed class GameVersionIdentityCatalog
    {
        public string ManifestSourceSha256 { get; private set; }
        public string BuildVerificationSha256 { get; private set; }
        public ReadOnlyCollection<GameVersionIdentity> Identities { get; private set; }
        private readonly Dictionary<string, GameVersionIdentity> identitiesBySha;
        private static readonly Lazy<GameVersionIdentityCatalog> EmbeddedCatalog =
            new Lazy<GameVersionIdentityCatalog>(() => LoadJson(
                EmbeddedApplicationData.ReadText(EmbeddedApplicationData.VersionIdentitiesResource)));

        private GameVersionIdentityCatalog(string manifestSourceSha256, string buildVerificationSha256,
            IList<GameVersionIdentity> identities)
        {
            ManifestSourceSha256 = manifestSourceSha256 ?? String.Empty;
            BuildVerificationSha256 = buildVerificationSha256 ?? String.Empty;
            Identities = new ReadOnlyCollection<GameVersionIdentity>(new List<GameVersionIdentity>(identities));
            identitiesBySha = new Dictionary<string, GameVersionIdentity>(StringComparer.OrdinalIgnoreCase);
            foreach (GameVersionIdentity identity in Identities)
            {
                if (!identitiesBySha.ContainsKey(identity.Sha256))
                {
                    identitiesBySha.Add(identity.Sha256, identity);
                }
            }
        }

        public GameVersionIdentity Find(string sha256)
        {
            if (String.IsNullOrEmpty(sha256)) return null;
            GameVersionIdentity identity;
            return identitiesBySha.TryGetValue(sha256.ToLowerInvariant(), out identity) ? identity : null;
        }

        public static GameVersionIdentityCatalog LoadEmbedded()
        {
            // Embedded identities are immutable. File/JSON catalogs remain independent,
            // and executable inspection still performs both physical reads every time.
            return EmbeddedCatalog.Value;
        }

        public static GameVersionIdentityCatalog LoadFile(string path)
        {
            return LoadJson(File.ReadAllText(path, System.Text.Encoding.UTF8));
        }

        public static GameVersionIdentityCatalog LoadJson(string json)
        {
            if (String.IsNullOrWhiteSpace(json)) throw new ArgumentException("JSON 文本不能为空。", "json");
            JavaScriptSerializer serializer = new JavaScriptSerializer { MaxJsonLength = 10 * 1024 * 1024 };
            Dictionary<string, object> root = serializer.DeserializeObject(json) as Dictionary<string, object>;
            if (root == null) throw new InvalidDataException("版本身份清单格式无效。");

            if (!root.ContainsKey("schema_version") || Convert.ToInt32(root["schema_version"], CultureInfo.InvariantCulture) != 1)
                throw new InvalidDataException("版本身份清单 schema_version 不受支持。");

            string manifestSourceSha = root.ContainsKey("manifest_source_sha256")
                ? Convert.ToString(root["manifest_source_sha256"], CultureInfo.InvariantCulture) : String.Empty;
            string buildVerificationSha = root.ContainsKey("build_verification_sha256")
                ? Convert.ToString(root["build_verification_sha256"], CultureInfo.InvariantCulture) : String.Empty;

            object[] entries = root["identities"] as object[];
            if (entries == null || entries.Length == 0)
                throw new InvalidDataException("版本身份清单缺少身份条目。");

            List<GameVersionIdentity> list = new List<GameVersionIdentity>();
            HashSet<string> seenShas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object item in entries)
            {
                Dictionary<string, object> entry = item as Dictionary<string, object>;
                if (entry == null) throw new InvalidDataException("版本身份条目必须是对象。");

                string sha256 = ReadString(entry, "sha256");
                if (String.IsNullOrWhiteSpace(sha256) || sha256.Length != 64 || !System.Text.RegularExpressions.Regex.IsMatch(sha256, "^[0-9a-fA-F]{64}$"))
                    throw new InvalidDataException("版本身份清单包含无效 SHA-256：" + (sha256 ?? "<null>"));

                if (!seenShas.Add(sha256))
                    throw new InvalidDataException("版本身份清单包含重复 SHA-256 身份条目：" + sha256);

                long bytes = entry.ContainsKey("bytes") ? Convert.ToInt64(entry["bytes"], CultureInfo.InvariantCulture) : 0L;
                string familyStr = ReadString(entry, "family");
                GameVersionFamily family = GameVersionFamily.Unknown;
                if (String.Equals(familyStr, "EngGog", StringComparison.OrdinalIgnoreCase)) family = GameVersionFamily.EngGog;
                else if (String.Equals(familyStr, "ChineseCompact", StringComparison.OrdinalIgnoreCase)) family = GameVersionFamily.ChineseCompact;
                else if (String.Equals(familyStr, "ChineseB042", StringComparison.OrdinalIgnoreCase)) family = GameVersionFamily.ChineseB042;
                else if (String.Equals(familyStr, "OfficialChinese", StringComparison.OrdinalIgnoreCase)) family = GameVersionFamily.OfficialChinese;

                string edition = ReadString(entry, "edition");
                string language = ReadString(entry, "language");
                string resolution = ReadString(entry, "resolution");
                bool animationFix = entry.ContainsKey("animation_fix") && Convert.ToBoolean(entry["animation_fix"], CultureInfo.InvariantCulture);
                bool supportsModel = entry.ContainsKey("supports_model_editing") && Convert.ToBoolean(entry["supports_model_editing"], CultureInfo.InvariantCulture);
                bool supportsPoseidon = entry.ContainsKey("supports_poseidon_expansion") && Convert.ToBoolean(entry["supports_poseidon_expansion"], CultureInfo.InvariantCulture);
                string modelStatus = ReadString(entry, "model_compatibility_status");
                string exeStatus = ReadString(entry, "exe_patch_compatibility_status");
                string manifestKey = ReadString(entry, "manifest_key");
                string manifestSource = ReadString(entry, "manifest_source");

                list.Add(new GameVersionIdentity(sha256, bytes, family, edition, language, resolution,
                    animationFix, supportsModel, supportsPoseidon, modelStatus, exeStatus, manifestKey,
                    manifestSource, manifestSourceSha, buildVerificationSha));
            }

            return new GameVersionIdentityCatalog(manifestSourceSha, buildVerificationSha, list);
        }

        private static string ReadString(Dictionary<string, object> dict, string key)
        {
            object val;
            return dict.TryGetValue(key, out val) ? Convert.ToString(val, CultureInfo.InvariantCulture) : String.Empty;
        }
    }

    public static class GameVersionIdentityService
    {
        private sealed class IdentityMemo
        {
            internal readonly object Sync = new object();
            internal readonly Dictionary<string, GameVersionIdentity> Values = new Dictionary<string, GameVersionIdentity>();
            internal readonly Queue<string> Order = new Queue<string>();
        }
        private static readonly ConditionalWeakTable<GameVersionIdentityCatalog, IdentityMemo> IdentityMemos =
            new ConditionalWeakTable<GameVersionIdentityCatalog, IdentityMemo>();

        private static readonly Lazy<GameVersionIdentityCatalog> DefaultCatalog =
            new Lazy<GameVersionIdentityCatalog>(GameVersionIdentityCatalog.LoadEmbedded);

        public static GameVersionIdentityCatalog GetDefaultCatalog()
        {
            return DefaultCatalog.Value;
        }

        public static GameVersionIdentity InspectExecutable(string executablePath,
            IModelFileOperations files, IGameProcessInspector gameProcesses,
            GameVersionIdentityCatalog catalog = null)
        {
            if (String.IsNullOrWhiteSpace(executablePath)) throw new ArgumentException("必须指定可执行文件路径。", "executablePath");
            if (files == null) throw new ArgumentNullException("files");
            if (!files.FileExists(executablePath)) throw new FileNotFoundException("未找到可执行文件。", executablePath);

            byte[] bytes = files.ReadAllBytes(executablePath);
            byte[] recheckBytes = files.ReadAllBytes(executablePath);
            string sha1 = ModelEditService.Sha256(bytes);
            string sha2 = ModelEditService.Sha256(recheckBytes);
            if (!String.Equals(sha1, sha2, StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("可执行文件在读取期间发生外部并发修改；中止身份识别。");
            }
            return InspectBytes(bytes, Path.GetDirectoryName(executablePath), files, gameProcesses, catalog);
        }

        public static GameVersionIdentity InspectBytes(byte[] bytes, string targetDirectory,
            IModelFileOperations files, IGameProcessInspector gameProcesses,
            GameVersionIdentityCatalog catalog = null)
        {
            if (bytes == null) throw new ArgumentNullException("bytes");
            GameVersionIdentityCatalog activeCatalog = catalog ?? GetDefaultCatalog();
            string sha256 = ModelEditService.Sha256(bytes);
            // Only the pure byte+catalog identity is memoized. InspectExecutable still performs
            // both physical reads and verifies them on every call; no path/process/CAS gate is cached.
            IdentityMemo memo = IdentityMemos.GetValue(activeCatalog, key => new IdentityMemo());
            GameVersionIdentity value;
            lock (memo.Sync) if (memo.Values.TryGetValue(sha256, out value)) return value;
            value = InspectBytesCore(bytes, targetDirectory, files, gameProcesses, activeCatalog, sha256);
            lock (memo.Sync)
            {
                if (!memo.Values.ContainsKey(sha256))
                {
                    while (memo.Order.Count >= 8) memo.Values.Remove(memo.Order.Dequeue());
                    memo.Values.Add(sha256, value);
                    memo.Order.Enqueue(sha256);
                }
            }
            return value;
        }

        private static GameVersionIdentity InspectBytesCore(byte[] bytes, string targetDirectory,
            IModelFileOperations files, IGameProcessInspector gameProcesses,
            GameVersionIdentityCatalog activeCatalog, string sha256)
        {
            // Exact registrations keep their established identity metadata, even if
            // a future PE parser learns about additional external section names.
            GameVersionIdentity exact = activeCatalog.Find(sha256);
            if (exact != null) return exact;

            // Current source/compact combinations have one byte interpreter.
            // In-place features may legitimately remove an empty modifier
            // container in either family; the legacy identity path below only
            // recognized that no-container case for the English raw length.
            // Use the complete canonical-SHA/feature/layer result that also
            // governs localization, rather than recreating a second classifier.
            UnifiedExecutableState unified = UnifiedExecutableCore.Inspect(bytes);
            if (unified.Supported)
            {
                GameVersionIdentity basis = activeCatalog.Find(unified.Canonical.Sha256);
                if (basis != null && basis.Family == unified.Family)
                {
                    List<string> labels = new List<string>();
                    if (unified.HasManagedPatches) labels.Add("已应用受管理修改");
                    if (unified.Animation) labels.Add("组合动画修复");
                    if (unified.AnimationFreeze) labels.Add("动画静止修复");
                    if (unified.Full4k) labels.Add("完整4K视口");
                    if (unified.CustomAdventure) labels.Add("自定义冒险修复");
                    if (unified.LegacyFps60) labels.Add("60FPS");
                    if (unified.Uncapped) labels.Add("解除帧率上限");
                    if (unified.TextBounds) labels.Add("文字边界修复");
                    if (unified.EntityCapacity) labels.Add(unified.CapacityRevision == 2 ? "数据上限翻倍" : "旧实体扩容2999");
                    if (unified.KeyboardRemapping) labels.Add("自定义键位绑定");
                    if (unified.CityExport) labels.Add("城市全景图导出");
                    string edition = basis.Edition + (labels.Count == 0 ? String.Empty :
                        "（" + String.Join("、", labels.ToArray()) + "）");
                    return new GameVersionIdentity(sha256, bytes.Length, basis.Family, edition,
                        basis.Language, unified.Resolution ?? "original", unified.Animation,
                        basis.SupportsModelEditing, basis.SupportsPoseidonExpansion,
                        basis.ModelCompatibilityStatus, "已登记的汉化、显示修复与修改组合",
                        basis.ManifestKey, "unified_core", basis.ManifestSourceSha256,
                        basis.BuildVerificationSha256, basis.Sha256, unified.LegacyFps60,
                        unified.TextBounds, unified.Uncapped);
                }
            }

            // Historical Model-only cave identities and caller-supplied identity
            // catalogs retain their previous strict fallback. This does not grant
            // executable writing to a combination rejected by the unified core.
            try
            {
                ExecutableCompatibilityLayerStack layers = ExecutableCompatibilityLayers.StripAll(bytes);
                // New native features require the complete unified identity above;
                // historical Model-only fallbacks must not broaden their support.
                if (layers.KeyboardRemapping || layers.CityExport)
                    return GameVersionIdentity.CreateUnknown(sha256, bytes.Length);
                if (layers.HasLayers)
                {
                    GameVersionIdentity basis = InspectBytes(layers.BaseBytes, targetDirectory, files, gameProcesses, activeCatalog);
                    if (basis.Family != GameVersionFamily.EngGog && basis.Family != GameVersionFamily.ChineseCompact)
                        return GameVersionIdentity.CreateUnknown(sha256, bytes.Length);
                    List<string> layerLabels = new List<string>();
                    if (layers.Animation) layerLabels.Add("组合动画修复");
                    if (layers.AnimationFreeze) layerLabels.Add("动画静止修复");
                    if (layers.Full4k) layerLabels.Add("完整4K视口");
                    if (layers.CustomAdventure) layerLabels.Add("冒险修复v" + layers.AdventureRevision);
                    if (layers.Fps60) layerLabels.Add("60FPS");
                    if (layers.UncappedFrameRate) layerLabels.Add("解除帧率上限");
                    if (layers.TextBounds) layerLabels.Add("文字边界修复");
                    if (layers.EntityCapacity) layerLabels.Add(layers.CapacityRevision == 2 ? "数据上限翻倍" : "旧实体扩容2999");
                    string edition = basis.Edition + (layerLabels.Count == 0 ? String.Empty : "（" + String.Join("、", layerLabels.ToArray()) + "）");
                    return new GameVersionIdentity(sha256, bytes.Length, basis.Family,
                        edition, basis.Language, basis.Resolution, basis.AnimationFrameFix || layers.Animation,
                        basis.SupportsModelEditing, basis.SupportsPoseidonExpansion, basis.ModelCompatibilityStatus,
                        basis.ExePatchCompatibilityStatus, basis.ManifestKey, basis.ManifestSource,
                        basis.ManifestSourceSha256, basis.BuildVerificationSha256, basis.BaselineSha256,
                        basis.Fps60 || layers.Fps60, basis.TextBoundsFix || layers.TextBounds,
                        basis.UncappedFrameRate || layers.UncappedFrameRate);
                }
            }
            catch (Exception error)
            {
                if (!(error is InvalidDataException) && !(error is ArgumentException) && !(error is OverflowException)) throw;
                return GameVersionIdentity.CreateUnknown(sha256, bytes.Length);
            }

            // 1. Direct match in catalog (GOG original, 20 Chinese compact states, b042, Official Chinese)
            // Retain strictly recognized legacy combinations for Model only.
            // Their EXE edits remain blocked by the current container service.
            GameVersionIdentity legacy = LegacyExecutableIdentity.TryInspect(bytes, activeCatalog);
            if (legacy != null) return legacy;

            // 2. Reject unrecognized legacy code cave modifications immediately
            if (ExecutableRegionRegistry.IsLegacyCodeCavePatched(bytes))
            {
                return GameVersionIdentity.CreateUnknown(sha256, bytes.Length);
            }

            // 3. Test if it is a containerized image (.ztw01) with valid registered patches
            bool hasContainer = false;
            try
            {
                hasContainer = PeSectionService.HasContainerSection(bytes);
            }
            catch
            {
                hasContainer = false;
            }

            if (hasContainer)
            {
                try
                {
                    PeImageInfo info = PeSectionService.Parse(bytes);
                    PeSectionHeader container = info.ContainerSection;
                    GameVersionFamily family = GameVersionFamily.Unknown;

                    if (container.VirtualAddress == PeSectionService.EngGogContainerRva &&
                        container.PointerToRawData == PeSectionService.EngGogContainerFileOffset)
                    {
                        family = GameVersionFamily.EngGog;
                    }
                    else if (container.VirtualAddress == PeSectionService.ChineseCompactContainerRva &&
                             container.PointerToRawData == PeSectionService.ChineseCompactContainerFileOffset)
                    {
                        family = GameVersionFamily.ChineseCompact;
                    }

                    if (family != GameVersionFamily.Unknown)
                    {
                        PeSectionService.ValidateContainerSection(info, container, family);
                        ManagedFrameState.ValidateExecutableState(bytes, info);
                        if (!PeSectionService.HasUnknownContainerBytes(bytes, container, TradeStoragePatchCatalog.CodeEnd))
                        {
                            // Old 4 KiB containers have no B-batch records. Pad only
                            // after physical structure/padding validation; never write here.
                            byte[] classificationBytes = PeSectionService.EnsureContainerSection(bytes, family);
                            // Revert all registered patches to verify clean baseline
                            ExecutablePatchCatalog patchCatalog = (family == GameVersionFamily.EngGog)
                                ? ExecutablePatchCatalog.ForEngGog()
                                : ExecutablePatchCatalog.ForChineseCompact();
                            // Classify exact legacy all-on layouts using the same read-only
                            // selection semantics as the feature service; keep input/SHA intact.
                            MarketStock09Layout.NormalizeHistorical(ref classificationBytes, patchCatalog);
                            WalkerSelectionMigration.NormalizeHistorical(ref classificationBytes, patchCatalog);
                            IList<ExecutablePatchDefinition> definitions = patchCatalog.Definitions;

                            byte[] normalized = (byte[])classificationBytes.Clone();
                            bool patchesValid = true;
                            bool legacyIndustryDispatch = false;
                            var componentStates = new Dictionary<string, ExecutablePatchState>(StringComparer.Ordinal);

                            foreach (ExecutablePatchDefinition def in definitions)
                            {
                                bool matchesOrig = true;
                                foreach (ExecutablePatchRange r in def.Ranges)
                                {
                                    if (r.FileOffset + r.OriginalBytes.Length > classificationBytes.Length) { patchesValid = false; break; }
                                    for (int i = 0; i < r.OriginalBytes.Length; i++)
                                        if (classificationBytes[r.FileOffset + i] != r.OriginalBytes[i]) matchesOrig = false;
                                }
                                if (!patchesValid) break;
                                if (!matchesOrig)
                                {
                                    bool matchesVariant = false;
                                    foreach (ExecutablePatchVariant v in def.RecognitionVariants)
                                    {
                                        bool vMatch = true;
                                        foreach (ExecutablePatchRange r in v.Ranges)
                                        {
                                            for (int i = 0; i < r.PatchedBytes.Length; i++)
                                                if (classificationBytes[r.FileOffset + i] != r.PatchedBytes[i]) { vMatch = false; break; }
                                            if (!vMatch) break;
                                        }
                                        if (vMatch)
                                        {
                                            matchesVariant = true;
                                            if (def.Id == IndustrySupplyPatchCatalog.DispatchComponentId &&
                                                def.LegacyRecognitionVariants.Contains(v)) legacyIndustryDispatch = true;
                                            break;
                                        }
                                    }
                                    if (!matchesVariant) { patchesValid = false; break; }
                                    // Revert this definition to original
                                    foreach (ExecutablePatchRange r in def.Ranges)
                                        Buffer.BlockCopy(r.OriginalBytes, 0, normalized, r.FileOffset, r.OriginalBytes.Length);
                                }
                                componentStates[def.Id] = matchesOrig ? ExecutablePatchState.Original : ExecutablePatchState.Applied;
                            }

                            string dependencyReason;
                            patchesValid = patchesValid && BatchBComponentRules.IsConsistent(componentStates, out dependencyReason);
                            patchesValid = patchesValid && (!legacyIndustryDispatch ||
                                IndustrySupplyPatchCatalog.IsLegacyDispatchCompatible(componentStates, classificationBytes, family));

                            if (patchesValid)
                            {
                                byte[] stripped = PeSectionService.StripContainerSection(normalized);
                                string strippedSha = ModelEditService.Sha256(stripped);

                                GameVersionIdentity baseIdentity = activeCatalog.Find(strippedSha);
                                if (baseIdentity != null && baseIdentity.Family == family)
                                {
                                    if (family == GameVersionFamily.EngGog)
                                    {
                                        return GameVersionIdentity.CreateEngGogPatched(sha256, bytes.Length,
                                            activeCatalog.ManifestSourceSha256, activeCatalog.BuildVerificationSha256,
                                            baseIdentity.Sha256, baseIdentity.Resolution, baseIdentity.AnimationFrameFix);
                                    }
                                    else if (family == GameVersionFamily.ChineseCompact)
                                    {
                                        return GameVersionIdentity.CreateChineseCompactPatched(sha256, bytes.Length,
                                            baseIdentity.Resolution, baseIdentity.AnimationFrameFix,
                                            activeCatalog.ManifestSourceSha256, activeCatalog.BuildVerificationSha256,
                                            baseIdentity.Sha256);
                                    }
                                }
                            }
                        }
                    }
                }
                catch
                {
                    // Fall through to unknown on any parse or validation failure
                }
            }

            // 4. Test if it is an uncontainerized ENG GOG image with valid in-place registered patches (e.g. T20 in-place sanctuary)
            bool uncontainerized = false;
            try
            {
                uncontainerized = !PeSectionService.HasContainerSection(bytes);
            }
            catch
            {
                uncontainerized = false;
            }

            if (uncontainerized && bytes.Length == 2527232)
            {
                try
                {
                    byte[] normalized = (byte[])bytes.Clone();
                    bool patchesValid = true;
                    IList<ExecutablePatchDefinition> definitions = ExecutablePatchCatalog.ForEngGog().Definitions;

                    foreach (ExecutablePatchDefinition def in definitions)
                    {
                        bool withinBounds = true;
                        foreach (ExecutablePatchRange r in def.Ranges)
                        {
                            if (r.FileOffset + r.OriginalBytes.Length > bytes.Length) { withinBounds = false; break; }
                        }
                        if (!withinBounds) continue;

                        bool matchesOrig = true;
                        foreach (ExecutablePatchRange r in def.Ranges)
                        {
                            for (int i = 0; i < r.OriginalBytes.Length; i++)
                                if (bytes[r.FileOffset + i] != r.OriginalBytes[i]) matchesOrig = false;
                        }
                        if (!matchesOrig)
                        {
                            bool matchesVariant = false;
                            foreach (ExecutablePatchVariant v in def.RecognitionVariants)
                            {
                                bool vMatch = true;
                                foreach (ExecutablePatchRange r in v.Ranges)
                                {
                                    for (int i = 0; i < r.PatchedBytes.Length; i++)
                                        if (bytes[r.FileOffset + i] != r.PatchedBytes[i]) { vMatch = false; break; }
                                    if (!vMatch) break;
                                }
                                if (vMatch) { matchesVariant = true; break; }
                            }
                            if (!matchesVariant) { patchesValid = false; break; }
                            foreach (ExecutablePatchRange r in def.Ranges)
                                Buffer.BlockCopy(r.OriginalBytes, 0, normalized, r.FileOffset, r.OriginalBytes.Length);
                        }
                    }

                    if (patchesValid)
                    {
                        string normalizedSha = ModelEditService.Sha256(normalized);
                        GameVersionIdentity baseIdentity = activeCatalog.Find(normalizedSha);
                        if (baseIdentity != null && baseIdentity.Family == GameVersionFamily.EngGog)
                        {
                            return GameVersionIdentity.CreateEngGogPatched(sha256, bytes.Length,
                                activeCatalog.ManifestSourceSha256, activeCatalog.BuildVerificationSha256,
                                baseIdentity.Sha256);
                        }
                    }
                }
                catch
                {
                    // Fall through to unknown
                }
            }

            // 5. Unknown version
            return GameVersionIdentity.CreateUnknown(sha256, bytes.Length);
        }
    }
}
