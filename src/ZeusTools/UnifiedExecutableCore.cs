using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ZeusTweaker
{
    /// <summary>
    /// The executable portion of one game snapshot. Every accepted snapshot is
    /// reduced to a complete hash-registered base and exact registered choices.
    /// No installation receipt or file-system observation supplies executable state.
    /// </summary>
    internal sealed class UnifiedExecutableState
    {
        public bool Supported { get; private set; }
        public string Message { get; private set; }
        public string Fingerprint { get; private set; }
        public string Layout { get; private set; }
        public GameVersionFamily Family { get; private set; }
        public bool Chinese { get; private set; }
        public string Resolution { get; private set; }
        public bool Animation { get; private set; }
        public bool Uncapped { get; private set; }
        public bool EntityCapacity { get; private set; }
        public int CapacityRevision { get; private set; }
        public bool CustomAdventure { get; private set; }
        public bool AnimationFreeze { get; private set; }
        public bool LegacyFps60 { get; private set; }
        public bool TextBounds { get; private set; }
        public bool Full4k { get; private set; }
        public bool KeyboardRemapping { get; private set; }
        public bool CityExport { get; private set; }
        public bool RuntimeResolution { get; private set; }
        public bool QolNeedsUpgrade { get; private set; }
        public bool HasManagedPatches { get { return AppliedFeatureCount != 0; } }
        public int AppliedFeatureCount { get; private set; }
        private readonly Dictionary<string, string> featureVariants;
        public IDictionary<string, string> FeatureVariants
        { get { return new Dictionary<string, string>(featureVariants, StringComparer.Ordinal); } }
        public ExecutablePatchInspection ModifierInspection { get; private set; }
        internal UnifiedCanonicalImage Canonical { get; private set; }

        internal UnifiedExecutableState(string fingerprint, string message)
        {
            Fingerprint = fingerprint;
            Message = message;
            Family = GameVersionFamily.Unknown;
            featureVariants = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        internal UnifiedExecutableState(string fingerprint, UnifiedCanonicalImage canonical,
            ExecutableCompatibilityLayerStack layers, IDictionary<string, string> variants,
            ExecutablePatchInspection inspection)
        {
            Supported = true;
            Message = "EXE 基准、受管理功能及附加补丁字节均已识别。";
            Fingerprint = fingerprint;
            Canonical = canonical;
            Layout = canonical.Layout;
            Chinese = canonical.Chinese;
            Family = canonical.Layout == "b042" ? GameVersionFamily.ChineseB042 :
                canonical.Chinese ? GameVersionFamily.ChineseCompact : GameVersionFamily.EngGog;
            Resolution = layers.RuntimeResolution ?? UnifiedExecutableCore.NormalizeResolution(canonical.Resolution);
            RuntimeResolution = layers.RuntimeResolution != null;
            Animation = canonical.Animation || layers.Animation;
            Uncapped = layers.UncappedFrameRate;
            EntityCapacity = layers.EntityCapacity; CapacityRevision = layers.CapacityRevision;
            CustomAdventure = layers.CustomAdventure;
            AnimationFreeze = layers.AnimationFreeze;
            LegacyFps60 = layers.Fps60;
            TextBounds = layers.TextBounds;
            Full4k = layers.Full4k;
            KeyboardRemapping = layers.KeyboardRemapping; CityExport = layers.CityExport;
            QolNeedsUpgrade = (layers.QolRevision > 0 && layers.QolRevision < 7) || (Resolution != null && !RuntimeResolution);
            if ((KeyboardRemapping || CityExport || RuntimeResolution) && layers.QolChinese != Chinese)
                throw new InvalidDataException("快捷键与城市导出语言记录与登记的游戏基底不符。");
            featureVariants = new Dictionary<string, string>(variants, StringComparer.Ordinal);
            AppliedFeatureCount = variants.Count(pair => pair.Value != "original");
            ModifierInspection = inspection;
        }
    }

    /// <summary>
    /// Single pure executable interpreter/composer used by the combined tool.
    /// Python is a build-time producer of fixed payloads only. Runtime transforms
    /// use the same C# patch catalogs, layout normalizers and relocation routines
    /// as the modifier controls.
    /// </summary>
    internal static class UnifiedExecutableCore
    {
        internal const string Full4kResolution = "3840x2160";
        private static readonly Lazy<ExecutablePatchCatalog> EnglishCatalog =
            new Lazy<ExecutablePatchCatalog>(ExecutablePatchCatalog.ForEngGog);
        private static readonly Lazy<ExecutablePatchCatalog> ChineseCatalog =
            new Lazy<ExecutablePatchCatalog>(ExecutablePatchCatalog.ForChineseCompact);

        internal static string NormalizeResolution(string value)
        {
            return String.IsNullOrEmpty(value) || value == "original" ? null : value;
        }

        public static UnifiedExecutableState Inspect(byte[] input)
        {
            if (input == null) throw new ArgumentNullException("input");
            string fingerprint = ModelEditService.Sha256(input);
            try { return InspectCore(input, fingerprint); }
            catch (Exception error)
            {
                if (!(error is InvalidDataException) && !(error is ArgumentException) &&
                    !(error is OverflowException) && !(error is InvalidOperationException)) throw;
                return new UnifiedExecutableState(fingerprint, "EXE 含未知、损坏或不支持的字节，已阻止写入：" + error.Message);
            }
        }

        private static UnifiedExecutableState InspectCore(byte[] input, string fingerprint)
        {
            ExecutableCompatibilityLayerStack layers = ExecutableCompatibilityLayers.StripAll(input);
            byte[] basis = layers.BaseBytes;
            UnifiedCanonicalImage exact = FindCanonical(ModelEditService.Sha256(basis));
            if (exact != null)
            {
                var original = OriginalChoices(exact.Chinese);
                return new UnifiedExecutableState(fingerprint, exact, layers, original, null);
            }

            // Identity is never inferred from a few hooks or PE section names.
            // All registered hook ranges are restored below, and the entire
            // remaining image must then match one fixed canonical SHA.
            if (ExecutableRegionRegistry.IsLegacyCodeCavePatched(basis))
                throw new InvalidDataException("旧代码洞补丁没有安全的受管理迁移路径，请先恢复已登记基准。");

            PeImageInfo initial = PeSectionService.Parse(basis);
            GameVersionFamily family;
            if (initial.ContainerSection != null)
            {
                PeSectionHeader container = initial.ContainerSection;
                if (container.VirtualAddress == PeSectionService.EngGogContainerRva &&
                    container.PointerToRawData == PeSectionService.EngGogContainerFileOffset)
                    family = GameVersionFamily.EngGog;
                else if (container.VirtualAddress == PeSectionService.ChineseCompactContainerRva &&
                    container.PointerToRawData == PeSectionService.ChineseCompactContainerFileOffset)
                    family = GameVersionFamily.ChineseCompact;
                else throw new InvalidDataException("修改器容器没有登记的版本布局。");
                PeSectionService.ValidateContainerSection(initial, container, family);
                ManagedFrameState.ValidateExecutableState(basis, initial);
                if (PeSectionService.HasUnknownContainerBytes(basis, container))
                    throw new InvalidDataException("修改器容器未分配范围含未知非零字节。");
            }
            else
            {
                // These exact raw lengths belong to the two supported managed
                // families. EnsureContainerSection verifies the full PE layout;
                // the full normalized SHA below establishes the final identity.
                if (basis.Length == PeSectionService.EngGogContainerFileOffset)
                    family = GameVersionFamily.EngGog;
                else if (basis.Length == PeSectionService.ChineseCompactContainerFileOffset)
                    family = GameVersionFamily.ChineseCompact;
                else throw new InvalidDataException("不是已登记原版、汉化基准或受管理容器布局。");
            }

            ExecutablePatchCatalog catalog = Catalog(family);
            byte[] classified = PeSectionService.EnsureContainerSection(basis, family);
            MarketStock09Layout.NormalizeHistorical(ref classified, catalog);
            WalkerSelectionMigration.NormalizeHistorical(ref classified, catalog);
            var physicalChoices = new Dictionary<string, ExecutablePatchVariant>(StringComparer.Ordinal);
            byte[] clean = (byte[])classified.Clone();
            foreach (ExecutablePatchDefinition definition in catalog.Definitions)
            {
                if (MatchesOriginal(classified, definition.Ranges))
                    physicalChoices.Add(definition.Id, null);
                else
                {
                    ExecutablePatchVariant selected = definition.RecognitionVariants.FirstOrDefault(
                        variant => MatchesPatched(classified, variant.Ranges));
                    if (selected == null)
                        throw new InvalidDataException("受管理功能未完整匹配原版或已登记档位：" + definition.Id);
                    physicalChoices.Add(definition.Id, selected);
                }
                WriteRanges(clean, definition.Ranges, false);
            }
            clean = PeSectionService.StripContainerSection(clean);
            UnifiedCanonicalImage canonical = FindCanonical(ModelEditService.Sha256(clean));
            if (canonical == null || canonical.Layout == "b042" || canonical.Chinese != (family == GameVersionFamily.ChineseCompact))
                throw new InvalidDataException("恢复全部受管理范围后，完整 EXE SHA 不属于登记的同家族基准。");

            // Old compact generations may have a different clean base SHA from
            // the current modifier catalog. Preserve exact recognized historical
            // patch bytes while moving only the clean base to a current image.
            // The existing inspector then validates all component dependencies,
            // market combinations and historical-input constraints unchanged.
            UnifiedCanonicalImage current = SelectCanonical(canonical.Chinese,
                NormalizeResolution(canonical.Resolution), canonical.Animation);
            byte[] validation = PeSectionService.EnsureContainerSection(
                UnifiedPayload.Shared.ReadCanonical(current), family);
            foreach (ExecutablePatchVariant variant in physicalChoices.Values)
                if (variant != null) WriteRanges(validation, variant.Ranges, true);
            validation = ManagedFrameState.FinishPlan(validation);
            ExecutablePatchInspection inspection = ExecutablePatchService.InspectBytes(validation, catalog);
            if (!inspection.SupportedVersion || inspection.PatchStates.Values.Any(
                state => state != ExecutablePatchState.Original && state != ExecutablePatchState.Applied))
                throw new InvalidDataException(inspection.Message);
            var choices = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (ExecutablePatchDefinition definition in catalog.Definitions)
            {
                string variant = inspection.StateFor(definition.Id) == ExecutablePatchState.Applied
                    ? inspection.VariantFor(definition.Id) : "original";
                if (String.IsNullOrEmpty(variant))
                    throw new InvalidDataException("受管理功能缺少已登记档位：" + definition.Id);
                choices.Add(definition.Id, variant);
            }
            return new UnifiedExecutableState(fingerprint, canonical, layers, choices, inspection);
        }

        public static byte[] Render(byte[] input, UnifiedTargetState target)
        {
            if (input == null) throw new ArgumentNullException("input");
            if (target == null) throw new ArgumentNullException("target");
            return RenderInspected(InspectCore(input, ModelEditService.Sha256(input)), target);
        }

        // Internal planning seam: callers retain the freshly inspected snapshot;
        // public byte-input rendering always performs complete identity checks.
        internal static byte[] RenderInspected(UnifiedExecutableState current, UnifiedTargetState target)
        {
            if (current == null) throw new ArgumentNullException("current");
            if (target == null) throw new ArgumentNullException("target");
            if (!current.Supported) throw new InvalidDataException(current.Message);
            string resolution = NormalizeResolution(target.Resolution);
            UnifiedCanonicalImage selected = SelectCanonical(target.Chinese, resolution, target.Animation);
            byte[] output = UnifiedPayload.Shared.ReadCanonical(selected);

            // Rebuild by semantic IDs in the destination family. This relocates
            // every hook/call through its destination recipe; source container
            // bytes are never copied into the compact font or code sections.
            if (current.HasManagedPatches)
            {
                ExecutablePatchCatalog targetCatalog = Catalog(target.Chinese
                    ? GameVersionFamily.ChineseCompact : GameVersionFamily.EngGog);
                var desired = new Dictionary<string, string>(current.FeatureVariants, StringComparer.Ordinal);
                // Historical market tiers are recognition/restoration inputs.
                // Their next write retains the existing installer's explicit
                // cleanup semantics rather than activating a replacement tier.
                RetiredMarketPatchCatalog.NormalizeTargets(desired);
                string retiredResource;
                desired.TryGetValue(ResourceRequestPatchCatalog.GlobalResourceUnlockId, out retiredResource);
                desired.Remove(ResourceRequestPatchCatalog.GlobalResourceUnlockId);
                output = ExecutablePatchService.CreateCombinedPlan(output, targetCatalog, desired).OutputBytes;
                // Preserve a fully identified historical choice across language
                // and display rebuilds. Public plans cannot newly select it.
                if (!String.IsNullOrEmpty(retiredResource) && retiredResource != "original")
                {
                    ExecutablePatchDefinition retiredDefinition = targetCatalog.Find(ResourceRequestPatchCatalog.GlobalResourceUnlockId);
                    ExecutablePatchVariant retained = retiredDefinition.LegacyRecognitionVariants.SingleOrDefault(item => item.Id == retiredResource);
                    if (retained == null) throw new InvalidDataException("旧版仓储功能没有对应的安全重建配方。");
                    if (!MatchesOriginal(output, retiredDefinition.Ranges))
                        throw new InvalidDataException("旧版仓储功能的目标范围不是原版字节，已阻止重建。");
                    WriteRanges(output, retained.Ranges, true);
                }
            }
            output = ExecutableCompatibilityLayers.AttachUnifiedLayers(output,
                resolution == Full4kResolution, target.AnimationFreeze, target.Animation,
                target.Uncapped, target.Chinese, target.EntityCapacity, target.CustomAdventure,
                target.KeyboardRemapping, target.CityExport, resolution, target.EffectiveCapacityRevision);
            return output;
        }

        private static UnifiedCanonicalImage FindCanonical(string sha256)
        {
            // Current layout records take precedence when several metadata keys
            // identify identical bytes. The payload reader validates each record.
            return UnifiedPayload.Shared.CanonicalImages.OrderBy(item =>
                item.Layout == "source" || item.Layout == "compact" ? 0 : 1).FirstOrDefault(item =>
                    String.Equals(item.Sha256, sha256, StringComparison.OrdinalIgnoreCase));
        }

        private static UnifiedCanonicalImage SelectCanonical(bool chinese, string resolution, bool animation)
        {
            string layout = chinese ? "compact" : "source";
            UnifiedCanonicalImage result = UnifiedPayload.Shared.CanonicalImages.FirstOrDefault(item =>
                item.Layout == layout && item.Chinese == chinese && item.Animation == animation &&
                String.Equals(NormalizeResolution(item.Resolution), resolution, StringComparison.Ordinal));
            if (result == null) throw new InvalidDataException("没有登记目标语言、分辨率和动画组合：" +
                layout + "/" + (resolution ?? "original") + "/" + animation);
            return result;
        }

        private static ExecutablePatchCatalog Catalog(GameVersionFamily family)
        {
            return family == GameVersionFamily.ChineseCompact ? ChineseCatalog.Value :
                family == GameVersionFamily.EngGog ? EnglishCatalog.Value :
                throwUnsupportedFamily();
        }

        private static ExecutablePatchCatalog throwUnsupportedFamily()
        { throw new InvalidDataException("当前版本家族没有登记受管理 EXE 功能。"); }

        private static Dictionary<string, string> OriginalChoices(bool chinese)
        {
            return Catalog(chinese ? GameVersionFamily.ChineseCompact : GameVersionFamily.EngGog)
                .Definitions.ToDictionary(item => item.Id, item => "original", StringComparer.Ordinal);
        }

        private static bool MatchesOriginal(byte[] bytes, IList<ExecutablePatchRange> ranges)
        {
            return ranges.All(range => Matches(bytes, range.FileOffset, range.OriginalBytes));
        }

        private static bool MatchesPatched(byte[] bytes, IList<ExecutablePatchRange> ranges)
        {
            return ranges.All(range => Matches(bytes, range.FileOffset, range.PatchedBytes));
        }

        private static bool Matches(byte[] bytes, int offset, byte[] expected)
        {
            if (offset < 0 || offset > bytes.Length - expected.Length) return false;
            for (int i = 0; i < expected.Length; i++) if (bytes[offset + i] != expected[i]) return false;
            return true;
        }

        private static void WriteRanges(byte[] output, IList<ExecutablePatchRange> ranges, bool patched)
        {
            foreach (ExecutablePatchRange range in ranges)
            {
                byte[] bytes = patched ? range.PatchedBytes : range.OriginalBytes;
                if (range.FileOffset < 0 || range.FileOffset > output.Length - bytes.Length)
                    throw new InvalidDataException("登记的 EXE 功能范围超出文件。");
                Buffer.BlockCopy(bytes, 0, output, range.FileOffset, bytes.Length);
            }
        }
    }

    internal static partial class ExecutableCompatibilityLayers
    {
        // Keep the established layer order and metadata exactly. This narrow
        // entry point replaces the old installer runtime's second composer.
        internal static byte[] AttachUnifiedLayers(byte[] basis, bool full4k,
            bool animationFreeze, bool animation, bool uncapped, bool textBounds,
            bool entityCapacity, bool customAdventure, bool keyboardRemapping = false, bool cityExport = false, string runtimeResolution = null, int capacityRevision = 1)
        {
            byte[] output = basis;
            if (full4k) output = AttachFull4k(output);
            if (animationFreeze) output = AttachAnimationFreeze(output);
            if (animation) output = AnimationTimingSection.Attach(output);
            if (uncapped) output = AttachUncappedFrameRate(output);
            if (textBounds) output = AttachTextBounds(output);
            if (entityCapacity) {
                if (capacityRevision == 2) output = AttachDataLimits(output);
                else if (capacityRevision == 1) output = AttachEntityCapacity(output);
                else throw new InvalidDataException("数据上限版本未登记。");
            }
            if (customAdventure) output = AttachCustomAdventure(output, 2);
            if (keyboardRemapping || cityExport || runtimeResolution != null) output = QolCompatibility.Attach(output, keyboardRemapping, cityExport, textBounds, runtimeResolution);
            return output;
        }
    }
}
