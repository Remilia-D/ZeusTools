using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    /// <summary>
    /// Version-bound T08 candidates using dedicated .ztw01 PE section container.
    /// Supports both ENG GOG and Chinese Compact while leaving localization caves intact.
    /// </summary>
    internal static class ProductionPatchCandidateCatalog
    {
        internal const string LegacyOrdinaryProductionId = "production-fixed-presets";
        internal const string LegacyRemainingOrdinaryProductionId = "production-ordinary-remaining";
        // Kept as an alias for older C# callers; this ID is no longer a physical patch group.
        internal const string OrdinaryProductionId = LegacyRemainingOrdinaryProductionId;
        internal const string OrangeProductionId = "production-orange";
        internal const string AllOrdinaryProductionUiId = "production-ordinary-all";
        internal const string HorseMaximumId = "production-horse-maximum";
        internal const string ChariotMaximumId = "production-chariot-maximum";

        internal const string FarmWorkshopId = "production-farm-workshop";
        internal const string FarmId = "production-farm";
        internal const string WorkshopId = "production-workshop";
        internal const string GrapeId = "production-grape";
        internal const string OliveId = "production-olive";
        internal const string FishId = "production-fish";
        internal const string SeaUrchinId = "production-sea-urchin";
        internal const string HuntingMeatId = "production-hunting-meat";
        internal const string MarbleId = "production-marble";
        internal const string BronzeId = "production-bronze";
        internal const string OrichalcumId = "production-orichalcum";
        internal const string TimberId = "production-timber";
        internal const string LivestockId = "production-livestock";

        internal const int GuardHookOffset = 0xF70E1;
        internal const int GuardCaveLength = 0x40;
        internal const int StadiumRuntimeType = 80;

        internal static readonly IList<string> TierIds = new List<string>
        {
            "16", "32", "64", "128"
        }.AsReadOnly();

        internal sealed class OrdinaryGroup
        {
            internal string Id { get; private set; }
            internal string DisplayName { get; private set; }
            internal string ScopeDescription { get; private set; }

            internal OrdinaryGroup(string id, string displayName, string scopeDescription)
            {
                Id = id;
                DisplayName = displayName;
                ScopeDescription = scopeDescription;
            }
        }

        private static readonly IList<OrdinaryGroup> ordinaryGroups =
            new List<OrdinaryGroup>
            {
                new OrdinaryGroup(FarmId, "农场产量",
                    "农场产量可单独设档，不修改加工产量位点。该路径还涉及葡萄、橄榄与橙树的状态。"),
                new OrdinaryGroup(WorkshopId, "酒坊、油坊、铸像场、防具铺产量修改",
                    "酒坊、油坊、铸像场和防具铺共用同一设置，不修改农场产量位点；雕像按4个资源单位折算1尊。"),
                new OrdinaryGroup(GrapeId, "葡萄产量", "水果种植者小屋的葡萄产量可单独设档。"),
                new OrdinaryGroup(OliveId, "橄榄产量", "水果种植者小屋的橄榄产量可单独设档。"),
                new OrdinaryGroup(FishId, "鱼肉产量", "渔码头鱼肉产量可单独设档。"),
                new OrdinaryGroup(SeaUrchinId, "海胆产量", "海胆采集场产量可单独设档。"),
                new OrdinaryGroup(HuntingMeatId, "狩猎肉产量", "狩猎小屋肉类产量可单独设档。"),
                new OrdinaryGroup(MarbleId, "大理石与黑色大理石产量",
                    "石料加工场与黑色大理石加工场共用同一设置，不能分别选档。"),
                new OrdinaryGroup(BronzeId, "青铜产量", "青铜铸造厂产量可单独设档。"),
                new OrdinaryGroup(OrichalcumId, "山铜产量", "山铜精炼厂产量可单独设档。"),
                new OrdinaryGroup(TimberId, "木材产量", "木材厂产量可单独设档。"),
                new OrdinaryGroup(LivestockId, "牲畜产量",
                    "绵羊牧场、山羊牧场与围栏屠宰场共用同一设置；露天运动场仍采用原有数值。"),
                new OrdinaryGroup(OrangeProductionId, "橙园工舍产量",
                    "水果种植者小屋的橙子产量可单独设档；与农场共用果树状态处理路径。")
            }.AsReadOnly();

        internal static IList<OrdinaryGroup> OrdinaryGroups { get { return ordinaryGroups; } }

        internal static IList<string> OrdinaryGroupIds
        {
            get { return ordinaryGroups.Select(group => group.Id).ToList().AsReadOnly(); }
        }

        internal static IList<string> RemainingOrdinaryGroupIds
        {
            get { return ordinaryGroups.Where(group => group.Id != OrangeProductionId)
                .Select(group => group.Id).ToList().AsReadOnly(); }
        }

        internal static IList<string> AllProductionIds
        {
            get { return OrdinaryGroupIds.Concat(new[] { HorseMaximumId, ChariotMaximumId })
                .ToList().AsReadOnly(); }
        }

        internal static IList<string> LegacyAliasTargetIds(string id)
        {
            if (id == FarmWorkshopId) return new[] { FarmId, WorkshopId }.ToList().AsReadOnly();
            if (id == LegacyOrdinaryProductionId) return OrdinaryGroupIds;
            if (id == LegacyRemainingOrdinaryProductionId) return RemainingOrdinaryGroupIds;
            throw new ArgumentOutOfRangeException("id", "未知旧产业范围。");
        }

        internal static bool IsCandidateId(string id)
        {
            return IsOrdinaryGroupId(id) ||
                String.Equals(id, HorseMaximumId, StringComparison.Ordinal) ||
                String.Equals(id, ChariotMaximumId, StringComparison.Ordinal);
        }

        internal static bool IsOrdinaryGroupId(string id)
        {
            return ordinaryGroups.Any(group => String.Equals(group.Id, id, StringComparison.Ordinal));
        }

        internal static bool IsLegacyAliasId(string id)
        {
            return String.Equals(id, LegacyOrdinaryProductionId, StringComparison.Ordinal) ||
                String.Equals(id, LegacyRemainingOrdinaryProductionId, StringComparison.Ordinal) ||
                String.Equals(id, FarmWorkshopId, StringComparison.Ordinal);
        }

        internal static OrdinaryGroup FindOrdinaryGroup(string id)
        {
            return ordinaryGroups.FirstOrDefault(group => String.Equals(group.Id, id, StringComparison.Ordinal));
        }

        internal static Dictionary<string, string> ExpandLegacyOrdinaryTargetMap(
            IDictionary<string, string> targets)
        {
            Dictionary<string, string> expanded = new Dictionary<string, string>(StringComparer.Ordinal);
            Dictionary<string, string> explicitGroups = new Dictionary<string, string>(StringComparer.Ordinal);
            string legacyValue;
            if (targets != null && targets.TryGetValue(LegacyOrdinaryProductionId, out legacyValue))
                EnsureLegacyOrdinaryVariant(LegacyOrdinaryProductionId, legacyValue);
            if (targets != null && targets.TryGetValue(LegacyRemainingOrdinaryProductionId, out legacyValue))
                EnsureLegacyOrdinaryVariant(LegacyRemainingOrdinaryProductionId, legacyValue);
            if (targets != null && targets.TryGetValue(FarmWorkshopId, out legacyValue))
                EnsureLegacyOrdinaryVariant(FarmWorkshopId, legacyValue);
            if (targets != null)
            {
                foreach (KeyValuePair<string, string> target in targets)
                {
                    if (IsOrdinaryGroupId(target.Key)) explicitGroups[target.Key] = target.Value;
                    else if (!IsLegacyAliasId(target.Key)) expanded[target.Key] = target.Value;
                }
            }

            string fullVariant;
            if (targets != null && targets.TryGetValue(LegacyOrdinaryProductionId, out fullVariant))
                foreach (string id in OrdinaryGroupIds)
                    if (!explicitGroups.ContainsKey(id)) expanded[id] = fullVariant;

            string remainingVariant;
            if (targets != null && targets.TryGetValue(LegacyRemainingOrdinaryProductionId, out remainingVariant))
                foreach (string id in RemainingOrdinaryGroupIds)
                    if (!explicitGroups.ContainsKey(id)) expanded[id] = remainingVariant;

            string sharedVariant;
            if (targets != null && targets.TryGetValue(FarmWorkshopId, out sharedVariant))
                foreach (string id in LegacyAliasTargetIds(FarmWorkshopId))
                    if (!explicitGroups.ContainsKey(id)) expanded[id] = sharedVariant;

            foreach (KeyValuePair<string, string> explicitGroup in explicitGroups)
                expanded[explicitGroup.Key] = explicitGroup.Value;
            return expanded;
        }

        private static void EnsureLegacyOrdinaryVariant(string aliasId, string variantId)
        {
            if (!String.Equals(variantId, "original", StringComparison.Ordinal) &&
                !TierIds.Contains(variantId, StringComparer.Ordinal))
                throw new ArgumentException("旧普通产业方案包含未知档位：" + aliasId + "=" + variantId,
                    "targets");
        }

        internal static Dictionary<string, string> ExpandLegacyOrdinaryToggleMap(
            IDictionary<string, bool> toggles)
        {
            Dictionary<string, string> aliases = new Dictionary<string, string>(StringComparer.Ordinal);
            if (toggles != null)
            {
                bool enabled;
                if (toggles.TryGetValue(LegacyOrdinaryProductionId, out enabled))
                    aliases[LegacyOrdinaryProductionId] = enabled ? "64" : "original";
                if (toggles.TryGetValue(LegacyRemainingOrdinaryProductionId, out enabled))
                    aliases[LegacyRemainingOrdinaryProductionId] = enabled ? "64" : "original";
                if (toggles.TryGetValue(FarmWorkshopId, out enabled))
                    aliases[FarmWorkshopId] = enabled ? "64" : "original";
            }
            return ExpandLegacyOrdinaryTargetMap(aliases);
        }

        internal static IList<ExecutablePatchDefinition> CreateDefinitions(GameVersionFamily family = GameVersionFamily.EngGog)
        {
            uint containerRva;
            uint containerRaw;
            if (family == GameVersionFamily.EngGog)
            {
                containerRva = PeSectionService.EngGogContainerRva;
                containerRaw = PeSectionService.EngGogContainerFileOffset;
            }
            else if (family == GameVersionFamily.ChineseCompact)
            {
                containerRva = PeSectionService.ChineseCompactContainerRva;
                containerRaw = PeSectionService.ChineseCompactContainerFileOffset;
            }
            else
            {
                throw new ArgumentOutOfRangeException("family", "修改器功能候选仅支持 ENG GOG 及波塞冬汉化版 compact。");
            }

            List<ExecutablePatchDefinition> definitions = ordinaryGroups
                .Select(group => CreateOrdinaryProductionDefinition(group, containerRva, containerRaw)).ToList();
            definitions.Add(CreateHorseDefinition());
            definitions.Add(CreateChariotDefinition(containerRva, containerRaw));
            return definitions.AsReadOnly();
        }

        private static ExecutablePatchDefinition CreateHorseDefinition()
        {
            ExecutablePatchRange original = Range(0x90D4D,
                "BF 01 00 00 00", Hex("BF 01 00 00 00"));
            ExecutablePatchRange maximum = Range(0x90D4D,
                "BF 01 00 00 00", Hex("BF 06 00 00 00"));
            return ExecutablePatchDefinition.CreateVariantComposite(HorseMaximumId,
                "马匹产量：原版 / 一键最大 6 匹", false, "maximum",
                ExecutablePatchVariant.Create("original", "原版", original),
                ExecutablePatchVariant.Create("maximum", "一键最大（6 匹）", maximum));
        }

        private static ExecutablePatchDefinition CreateChariotDefinition(uint containerRva, uint containerRaw)
        {
            uint caveRva = containerRva + 0x000;
            uint caveRaw = containerRaw + 0x000;

            ExecutablePatchRange originalEntry = Range(0x8EFFA,
                "66 01 86 34 E7 92 00", Hex("66 01 86 34 E7 92 00"));
            ExecutablePatchRange originalCave = Range((int)caveRaw,
                new byte[16], new byte[16]);
            ExecutablePatchVariant original = ExecutablePatchVariant.Create("original", "原版",
                originalEntry, originalCave);

            ExecutablePatchRange maximumEntry = Range(0x8EFFA,
                "66 01 86 34 E7 92 00", PeSectionService.JumpWithPadding(0x8EFFA, caveRva, 7));
            ExecutablePatchRange maximumCave = Range((int)caveRaw,
                new byte[16], ChariotMaximumCave(caveRva));
            ExecutablePatchVariant maximum = ExecutablePatchVariant.Create("maximum", "一键最大（4 辆）",
                maximumEntry, maximumCave);

            return ExecutablePatchDefinition.CreateVariantComposite(ChariotMaximumId,
                "战车产量：原版 / 一键最大 4 辆", false, "maximum", original, maximum);
        }

        private static ExecutablePatchDefinition CreateOrdinaryProductionDefinition(OrdinaryGroup group,
            uint containerRva, uint containerRaw)
        {
            List<ExecutablePatchVariant> variants = new List<ExecutablePatchVariant>();
            List<ExecutablePatchRange> originalRanges = null;

            foreach (string tierId in TierIds)
            {
                int tier = Int32.Parse(tierId, System.Globalization.CultureInfo.InvariantCulture);
                List<ExecutablePatchRange> ranges = new List<ExecutablePatchRange>();
                BuildOrdinaryGroupRanges(group.Id, tier, ranges, containerRva, containerRaw);

                if (originalRanges == null)
                {
                    originalRanges = ranges.Select(range => Range(range.FileOffset,
                        range.OriginalBytes, range.OriginalBytes)).ToList();
                }

                string tierName = tier + " 资源单位";
                if (group.Id == WorkshopId)
                    tierName += tier == 128 ? "（雕像 32 件）" : tier == 64 ? "（雕像 16 件）" :
                        tier == 32 ? "（雕像 8 件）" : "（雕像 4 件）";
                variants.Add(ExecutablePatchVariant.Create(tierId, tierName, ranges.ToArray()));
            }

            variants.Insert(0, ExecutablePatchVariant.Create("original", "原版", originalRanges.ToArray()));

            return ExecutablePatchDefinition.CreateVariantComposite(
                group.Id,
                group.DisplayName + (group.Id == WorkshopId ? "（雕像按 4:1 折算）" : String.Empty),
                false, "64", variants.ToArray());
        }

        private static void BuildOrdinaryGroupRanges(string id, int tier,
            ICollection<ExecutablePatchRange> ranges, uint containerRva, uint containerRaw)
        {
            int amount = checked(tier * 100);
            switch (id)
            {
                case FarmId:
                    ranges.Add(Range(0xA9A72, "C1 E3 03", new byte[] { 0xC1, 0xE3,
                        (byte)(tier == 16 ? 4 : tier == 32 ? 5 : tier == 64 ? 6 : 7) }));
                    break;
                case WorkshopId:
                    ranges.Add(Range(0x8D459, "81 E7 D4 FE FF FF 81 C7 90 01 00 00",
                        Hex("81 E7 00 00 00 00 81 C7").Concat(BitConverter.GetBytes(amount)).ToArray()));
                    break;
                case GrapeId:
                    AddJumpToImmediateStub(ranges, 0x8DA9A, containerRva + 0x010, containerRaw + 0x010,
                        "8B 0D 40 39 F1 00", amount, 0x10);
                    break;
                case OliveId:
                    AddMovEdiPair(ranges, 0x8DB73, 0x8DB7C, amount);
                    break;
                case FishId:
                    AddJumpToImmediateStub(ranges, 0x90981, containerRva + 0x020, containerRaw + 0x020,
                        "8B 0D BC 97 FE 00", amount, 0x10);
                    break;
                case SeaUrchinId:
                    AddJumpToImmediateStub(ranges, 0x906BD, containerRva + 0x030, containerRaw + 0x030,
                        "8B 15 B8 97 FE 00", amount, 0x10);
                    break;
                case HuntingMeatId:
                    AddMovEdiPair(ranges, 0x8F21A, 0x8F223, amount);
                    break;
                case MarbleId:
                    AddJumpToMarbleStub(ranges, 0x8F9E2, containerRva + 0x040, containerRaw + 0x040,
                        amount, 0x18);
                    break;
                case BronzeId:
                    AddMovEdiPair(ranges, 0x8F654, 0x8F65D, amount);
                    break;
                case OrichalcumId:
                    AddMovEdiPair(ranges, 0x8F767, 0x8F770, amount);
                    break;
                case TimberId:
                    AddJumpToImmediateStub(ranges, 0x8D6E1, containerRva + 0x058, containerRaw + 0x058,
                        "8B 0D 40 39 F1 00", amount, 0x10);
                    break;
                case LivestockId:
                    ranges.Add(Range(GuardHookOffset, "80 BE 9B E6 92 00 04",
                        PeSectionService.JumpWithPadding(GuardHookOffset, containerRva + 0x068, 7)));
                    ranges.Add(Range((int)(containerRaw + 0x068), new byte[GuardCaveLength],
                        TypeGuardCave(amount, containerRva + 0x068)));
                    break;
                case OrangeProductionId:
                    AddMovEdiPair(ranges, 0x8DD1B, 0x8DD24, amount);
                    break;
                default:
                    throw new ArgumentOutOfRangeException("id", "未知普通产业产量分组：" + id);
            }
        }

        private static void AddMovEdiPair(ICollection<ExecutablePatchRange> ranges,
            int firstOffset, int secondOffset, int amount)
        {
            ranges.Add(Range(firstOffset, "BF 64 00 00 00", MovEdi(amount)));
            ranges.Add(Range(secondOffset, "BF 90 01 00 00", MovEdi(amount)));
        }

        private static void AddJumpToImmediateStub(ICollection<ExecutablePatchRange> ranges,
            uint entryRva, uint caveRva, uint caveRaw, string replayInstructionHex, int amount, int padLength)
        {
            byte[] replay = Hex(replayInstructionHex);
            int entryLength = replay.Length;
            List<byte> cave = new List<byte>();
            cave.AddRange(MovEdi(amount));
            cave.AddRange(replay);
            cave.AddRange(PeSectionService.NearJump((uint)(caveRva + cave.Count), (uint)(entryRva + entryLength)));
            while (cave.Count < padLength) cave.Add(0x00);

            ranges.Add(Range((int)entryRva, replay, PeSectionService.JumpWithPadding(entryRva, caveRva, entryLength)));
            ranges.Add(Range((int)caveRaw, new byte[cave.Count], cave.ToArray()));
        }

        private static void AddJumpToMarbleStub(ICollection<ExecutablePatchRange> ranges,
            uint entryRva, uint caveRva, uint caveRaw, int amount, int padLength)
        {
            byte[] replay = Hex("66 83 AE 94 E6 92 00 64");
            List<byte> cave = new List<byte>();
            cave.AddRange(MovEdi(amount));
            cave.AddRange(replay);
            cave.AddRange(PeSectionService.NearJump((uint)(caveRva + cave.Count), entryRva + 7));
            while (cave.Count < padLength) cave.Add(0x00);

            ranges.Add(Range((int)entryRva, "66 29 BE 94 E6 92 00", PeSectionService.JumpWithPadding(entryRva, caveRva, 7)));
            ranges.Add(Range((int)caveRaw, new byte[cave.Count], cave.ToArray()));
        }

        private static byte[] TypeGuardCave(int amount, uint caveRva)
        {
            List<byte> code = new List<byte>();
            code.Add(0x50); // preserve EAX used as AL by the preceding status test
            code.AddRange(Hex("66 8B 86 68 E6 92 00")); // mov ax,[esi+building.type]
            code.AddRange(Hex("66 83 F8 29")); // cmp ax,41
            int sheepBranch = AddShortBranch(code, 0x74); // je set-output
            code.AddRange(Hex("66 83 F8 2A")); // cmp ax,42
            int goatBranch = AddShortBranch(code, 0x74); // je set-output
            code.AddRange(Hex("66 3D D8 00")); // cmp ax,216
            int otherBranch = AddShortBranch(code, 0x75); // jne keep-original-output
            int setOutput = code.Count;
            code.AddRange(MovEdi(amount));
            int keepOriginalOutput = code.Count;
            code.Add(0x58); // pop eax
            code.AddRange(Hex("80 BE 9B E6 92 00 04")); // replay original cmp byte [esi+0x92e69b],4
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), GuardHookOffset + 7));
            PatchShortBranch(code, sheepBranch, setOutput);
            PatchShortBranch(code, goatBranch, setOutput);
            PatchShortBranch(code, otherBranch, keepOriginalOutput);
            if (code.Count > GuardCaveLength)
                throw new InvalidOperationException("T08 类型守卫超出分配的容器区间。");
            while (code.Count < GuardCaveLength) code.Add(0x00);
            return code.ToArray();
        }

        private static int AddShortBranch(IList<byte> code, byte opcode)
        {
            code.Add(opcode);
            int displacementIndex = code.Count;
            code.Add(0);
            return displacementIndex;
        }

        private static void PatchShortBranch(IList<byte> code, int displacementIndex, int targetOffset)
        {
            int displacement = targetOffset - (displacementIndex + 1);
            if (displacement < -128 || displacement > 127)
                throw new InvalidOperationException("T08 类型守卫的短跳转超出范围。");
            code[displacementIndex] = unchecked((byte)(sbyte)displacement);
        }

        private static byte[] ChariotMaximumCave(uint caveRva)
        {
            List<byte> code = new List<byte>(Hex("66 81 86 34 E7 92 00 90 01"));
            code.AddRange(PeSectionService.NearJump((uint)(caveRva + code.Count), 0x8EFFA + 7));
            while (code.Count < 16) code.Add(0x00);
            return code.ToArray();
        }

        private static byte[] MovEdi(int amount)
        {
            List<byte> result = new List<byte> { 0xBF };
            result.AddRange(BitConverter.GetBytes(amount));
            return result.ToArray();
        }

        private static ExecutablePatchRange Range(int offset, string original, byte[] patched)
        {
            return ExecutablePatchRange.Create(offset, Hex(original), patched);
        }

        private static ExecutablePatchRange Range(int offset, byte[] original, byte[] patched)
        {
            return ExecutablePatchRange.Create(offset, original, patched);
        }

        private static byte[] Hex(string value)
        {
            return PeSectionService.Hex(value);
        }
    }
}
