using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    /// <summary>
    /// Candidate housing-stock replenishment rules backed by the original
    /// delivery and requirement paths. The Cheat Engine numbers remain target
    /// candidates, while original Model, food capacity and independent goods limits stay live.
    /// </summary>
    // Exact T188 through T192 recipe, retained for strict legacy recognition.
    internal static class HousingSupplyT188LegacyLayout
    {
        internal const string ComponentId = "internal-housing-supply";

        internal const string WheatId = "housing-supply-wheat";
        internal const string OnionId = "housing-supply-onion";
        internal const string CarrotId = "housing-supply-carrot";
        internal const string CheeseId = "housing-supply-cheese";
        internal const string MeatId = "housing-supply-meat";
        internal const string UrchinId = "housing-supply-urchin";
        internal const string FishId = "housing-supply-fish";
        internal const string OrangesId = "housing-supply-oranges";
        internal const string OliveOilId = "housing-supply-olive-oil";
        internal const string WoolId = "housing-supply-wool";
        internal const string WineId = "housing-supply-wine";
        internal const string ArmorId = "housing-supply-armor";
        internal const string MountId = "housing-supply-mount";

        internal const int RegionStart = 0x1000;
        internal const int RegionEnd = 0x1800;
        internal const int CodeStart = 0x1000;
        internal const int CodeLength = 0x7F0;
        internal const int ParameterStart = 0x17F0;

        private const int HousingHook = 0x88237;
        private const int OriginalReturn = HousingHook + 6;
        private const int SkipTaxReturn = HousingHook + 10;
        private const uint ImageBase = 0x00400000;
        private const uint ResourceAvailabilityBase = 0x00FE93EC;
        private const uint ModelRequirementLookupRva = 0x00033D80;
        private const uint TotalHousingStockLookupRva = 0x000FF7B0;
        private const uint FirstTaxCursorAddress = 0x0092E6A6;
        private const int HousingRecordStride = 0x118;
        private const int MaximumHousingType = 0x0F;
        private const int AdvancedHousingType = 9;
        private const int LastScaledAdvancedHousingType = 14;
        private const uint MountCultureSelectorRva = 0x000200F0;
        private const int FoodCandidateTarget = 120;
        private const int OilCandidateTarget = 8;
        private const int WoolCandidateTarget = 8;
        private const int WineCandidateTarget = 22;
        private const int MilitaryCandidateTarget = 4;

        // Each offset is relative to the tax-loop cursor (row + 0x4E).
        private static readonly FoodOption[] foodOptions =
        {
            new FoodOption(WheatId, "住宅小麦自动补充", 7, 0x06),
            new FoodOption(OnionId, "住宅洋葱自动补充", 6, 0x08),
            new FoodOption(CarrotId, "住宅胡萝卜自动补充", 5, 0x0A),
            new FoodOption(CheeseId, "住宅奶酪自动补充", 4, 0x0C),
            new FoodOption(MeatId, "住宅肉类自动补充", 3, 0x0E),
            new FoodOption(UrchinId, "住宅海胆自动补充", 1, 0x10),
            new FoodOption(FishId, "住宅鱼类自动补充", 2, 0x12),
            new FoodOption(OrangesId, "住宅橙子自动补充", 8, 0x14)
        };

        private static readonly NonFoodOption[] nonFoodOptions =
        {
            // Match the original delivery table order: wool, oil, wine, armor, horses.
            new NonFoodOption(WoolId, "住宅羊毛自动补充", 14, 0x1A, WoolCandidateTarget, 9, -1, false),
            new NonFoodOption(OliveOilId, "住宅橄榄油自动补充", 20, 0x18, OilCandidateTarget, 10, -1, false),
            new NonFoodOption(WineId, "住宅葡萄酒自动补充", 21, 0x16, WineCandidateTarget, 11, -1, true),
            new NonFoodOption(ArmorId, "住宅铠甲自动补充", 18, 0x1C, MilitaryCandidateTarget, 12, 13, true),
            // Standard and alternate-culture mount rows both use resource/slot 15.
            // The native selector chooses which culture's availability flag to check.
            new NonFoodOption(MountId, "住宅战马／战车自动补充", 15, 0x24, MilitaryCandidateTarget, 7, 6, true)
        };

        private static readonly IList<Option> options = BuildOptions().AsReadOnly();

        internal sealed class Option
        {
            public string Id { get; private set; }
            public string DisplayName { get; private set; }
            public string Description { get; private set; }

            internal Option(string id, string displayName, string description)
            {
                Id = id;
                DisplayName = displayName;
                Description = description;
            }
        }

        private sealed class FoodOption
        {
            internal readonly string Id;
            internal readonly string DisplayName;
            internal readonly int ResourceId;
            internal readonly int CursorOffset;

            internal FoodOption(string id, string displayName, int resourceId, int cursorOffset)
            {
                Id = id;
                DisplayName = displayName;
                ResourceId = resourceId;
                CursorOffset = cursorOffset;
            }
        }

        private sealed class NonFoodOption
        {
            internal readonly string Id;
            internal readonly string DisplayName;
            internal readonly int ResourceId;
            internal readonly int CursorOffset;
            internal readonly int CandidateTarget;
            internal readonly int RequirementId;
            internal readonly int ExtraRequirementId;
            internal readonly bool AdvancedOnly;

            internal NonFoodOption(string id, string displayName, int resourceId, int cursorOffset,
                int candidateTarget, int requirementId, int extraRequirementId, bool advancedOnly)
            {
                Id = id;
                DisplayName = displayName;
                ResourceId = resourceId;
                CursorOffset = cursorOffset;
                CandidateTarget = candidateTarget;
                RequirementId = requirementId;
                ExtraRequirementId = extraRequirementId;
                AdvancedOnly = advancedOnly;
            }
        }

        internal static IList<Option> Options { get { return options; } }

        internal static bool IsCandidateId(string id)
        {
            return options.Any(option => String.Equals(option.Id, id, StringComparison.Ordinal));
        }

        internal static IEnumerable<ExecutablePatchDefinition> CreateDefinitions(GameVersionFamily family)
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
            else throw new ArgumentOutOfRangeException("family");

            ValidateAllocation();
            List<ExecutablePatchDefinition> definitions = new List<ExecutablePatchDefinition>();
            for (int index = 0; index < options.Count; index++)
                definitions.Add(CreateParameter(options[index], checked(ParameterStart + index), containerRaw));

            definitions.Add(CreateHousingComponent(containerRva, containerRaw));
            return definitions;
        }

        private static List<Option> BuildOptions()
        {
            List<Option> result = new List<Option>();
            foreach (FoodOption option in foodOptions)
                result.Add(new Option(option.Id, option.DisplayName,
                    "仅在该食物对当前场景开放时，按原版住宅总容量和所选开放食品数计算单项目标（不超过 120），" +
                    "再按剩余食品容量限制自动补充；已高于目标的库存保留，关闭后存量照常消费。"));

            foreach (NonFoodOption option in nonFoodOptions)
            {
                string scope = option.AdvancedOnly ? "仅高级住宅" : "住宅";
                string candidate = option.CandidateTarget.ToString();
                string capacity = option.ExtraRequirementId < 0
                    ? "原版需求容量"
                    : "原版需求容量及该物资专属限制";
                string description = scope + "在物资开放时按" + capacity +
                    "限制自动补充至候选目标 " + candidate + "；食品存量不占用该物资储量，已有较高库存保留，关闭后存量照常消费。";
                if (option.Id == MountId)
                    description = "仅对高级住宅生效；按当前文化检查战马／战车的开放状态，在住宅需求与独立储量限制内" +
                        "自动补充至最多 " + candidate + "；较高库存保留，关闭后存量自然消耗。";
                result.Add(new Option(option.Id, option.DisplayName, description));
            }
            return result;
        }

        private static ExecutablePatchDefinition CreateParameter(Option option, int slot, uint containerRaw)
        {
            ExecutablePatchRange original = ExecutablePatchRange.Create(
                checked((int)containerRaw + slot), new byte[] { 0 }, new byte[] { 0 });
            ExecutablePatchRange enabled = ExecutablePatchRange.Create(
                checked((int)containerRaw + slot), new byte[] { 0 }, new byte[] { 1 });
            return ExecutablePatchDefinition.CreateVariantComposite(option.Id, option.DisplayName,
                false, "enabled",
                ExecutablePatchVariant.Create("original", "原版", original),
                ExecutablePatchVariant.Create("enabled", "已开启", enabled));
        }

        private static ExecutablePatchDefinition CreateHousingComponent(uint containerRva, uint containerRaw)
        {
            byte[] original = Hex("8A 01 84 C0 74 04");
            byte[] code = CreateHousingCode(containerRva, CodeStart, true);
            byte[] hook = PeSectionService.JumpWithPadding(HousingHook,
                checked(containerRva + CodeStart), original.Length);
            ExecutablePatchRange hookRange = ExecutablePatchRange.Create(HousingHook, original, hook);
            ExecutablePatchRange codeRange = CodeRange(containerRaw, CodeStart, CodeLength, code);
            ExecutablePatchDefinition definition = CreateComponent(ComponentId,
                "住宅物资共享自动补充组件", hookRange, codeRange);

            // The beta7, beta8, and beta9 housing helper bytes are identical.
            // Keep that exact layout recognizable, while all plans write the new route.
            ExecutablePatchDefinition old = HousingSupplyLegacyLayout.CreateDefinitions(
                containerRva == PeSectionService.EngGogContainerRva
                    ? GameVersionFamily.EngGog : GameVersionFamily.ChineseCompact)
                .Single(item => item.Id == ComponentId);
            return definition.WithLegacyRecognition(new[] { old.FindVariant("enabled") }
                .Concat(old.LegacyRecognitionVariants).ToArray());
        }

        private static ExecutablePatchDefinition CreateComponent(string id, string name,
            params ExecutablePatchRange[] enabledRanges)
        {
            ExecutablePatchRange[] originalRanges = enabledRanges.Select(range =>
                ExecutablePatchRange.Create(range.FileOffset, range.OriginalBytes, range.OriginalBytes)).ToArray();
            return ExecutablePatchDefinition.CreateVariantComposite(id, name, false, "enabled",
                ExecutablePatchVariant.Create("original", "原版", originalRanges),
                ExecutablePatchVariant.Create("enabled", "已开启", enabledRanges));
        }

        private static ExecutablePatchRange CodeRange(uint containerRaw, int slot, int length, byte[] code)
        {
            if (code.Length > length)
                throw new InvalidOperationException("住宅自动补充代码超出登记槽：0x" + slot.ToString("X"));
            byte[] padded = code.Concat(Enumerable.Repeat((byte)0x90, length - code.Length)).ToArray();
            return ExecutablePatchRange.Create(checked((int)containerRaw + slot), new byte[length], padded);
        }

        private static byte[] CreateHousingCode(uint containerRva, int codeOffset,
            bool routeMountAvailabilityByCulture)
        {
            Code code = new Code(checked(containerRva + (uint)codeOffset));
            code.Emit("9C 60"); // Save flags and registers while preserving the original tax operation.

            // The tax cursor is row + 0x4E. Row byte +0 is the record marker,
            // word +0x10 is the 0..15 housing type, and byte +5 is the delivery marker.
            code.Emit("80 79 B2 01");
            code.Branch(0x85, "restore-original");
            code.Emit("66 83 79 C2 0F");
            code.Branch(0x87, "restore-original");
            code.Emit("80 79 B7 00");
            code.Branch(0x84, "restore-original");

            // Native 004FF7B0 totals only food resources 1..8. Non-food delivery
            // has its own per-item demand/storage limit, even when food is full.
            for (int index = 0; index < nonFoodOptions.Length; index++)
                AddNonFoodOption(code, containerRva, index + foodOptions.Length,
                    nonFoodOptions[index], "next-nonfood-" + index,
                    routeMountAvailabilityByCulture);

            EmitRemainingCapacity(code, "restore-original", "food");

            code.Emit("31 ED"); // EBP = selected, open food count.
            for (int index = 0; index < foodOptions.Length; index++)
            {
                string next = "food-count-next-" + index;
                EmitParameterAndResourceGuards(code, containerRva, index,
                    foodOptions[index].ResourceId, next);
                code.Emit("45");
                code.Label(next);
            }

            code.Emit("85 ED");
            code.Branch(0x8E, "restore-original");
            code.Emit("8B C7 31 D2 F7 F5"); // EAX = total cap / selected open food count.
            code.Emit("83 F8"); code.Emit(FoodCandidateTarget);
            code.Branch(0x86, "food-target-ready");
            code.Emit("B8"); code.Dword(FoodCandidateTarget);
            code.Label("food-target-ready");
            code.Emit("8B E8"); // EBP now carries the shared per-food target.

            for (int index = 0; index < foodOptions.Length; index++)
                AddFoodOption(code, containerRva, index, foodOptions[index], "next-food-" + index);

            code.Label("restore-original");
            code.Emit("61 9D 8A 01 84 C0"); // Restore state and replay MOV/TEST.
            code.Branch(0x84, "skip-tax-decrement");
            code.Jump(OriginalReturn);
            code.Label("skip-tax-decrement");
            code.Jump(SkipTaxReturn);
            return code.Finish(CodeLength);
        }

        private static void AddNonFoodOption(Code code, uint containerRva, int optionIndex,
            NonFoodOption option, string next, bool routeMountAvailabilityByCulture)
        {
            if (option.Id == MountId && routeMountAvailabilityByCulture)
            {
                // Skip the culture helper entirely when the shared Mount option is off.
                EmitParameterGuard(code, containerRva, optionIndex, next);
                if (option.AdvancedOnly) EmitAdvancedGuard(code, next);
                EmitMountResourceGuard(code, next);
            }
            else
            {
                EmitParameterAndResourceGuards(code, containerRva, optionIndex,
                    option.ResourceId, next);
                if (option.AdvancedOnly) EmitAdvancedGuard(code, next);
            }

            EmitModelRequirementCall(code, option.RequirementId, true,
                "delivery-rank-" + next);
            code.Emit("85 C0");
            code.Branch(0x8E, next); // A missing/nonpositive Model requirement has no safe target.

            // Original delivery scales by row byte +3 when it exceeds 1,
            // doubles for housing types 9..14, then doubles the result.
            code.Emit("80 79 B5 01");
            code.Branch(0x86, "size-ready-" + next);
            code.Emit("C1 E0 02");
            code.Label("size-ready-" + next);
            code.Emit("66 83 79 C2"); code.Emit(AdvancedHousingType);
            code.Branch(0x82, "type-scale-ready-" + next);
            code.Emit("66 83 79 C2"); code.Emit(LastScaledAdvancedHousingType);
            code.Branch(0x87, "type-scale-ready-" + next);
            code.Emit("D1 E0");
            code.Label("type-scale-ready-" + next);
            code.Emit("D1 E0");

            if (option.ExtraRequirementId >= 0)
            {
                code.Emit("8B F0"); // ESI = scaled delivery limit.
                EmitModelRequirementCall(code, option.ExtraRequirementId, false, null);
                code.Emit("85 C0");
                code.Branch(0x8E, next);
                code.Emit("3B C6");
                code.Branch(0x8D, "extra-cap-ready-" + next);
                code.Emit("8B F0");
                code.Label("extra-cap-ready-" + next);
                code.Emit("8B C6"); // EAX = min(scaled limit, item-specific limit).
            }

            code.Emit("83 F8"); code.Emit(option.CandidateTarget);
            code.Branch(0x8E, "candidate-cap-ready-" + next);
            code.Emit("B8"); code.Dword(checked((uint)option.CandidateTarget));
            code.Label("candidate-cap-ready-" + next);

            code.Emit("0F B7 51"); code.Emit(option.CursorOffset); // EDX = unsigned WORD stock.
            code.Emit("3B D0");
            code.Branch(0x83, next); // Preserve stock at/above the target.
            code.Emit("29 D0"); // EAX = target - current stock.
            code.Emit("66 01 41"); code.Emit(option.CursorOffset); // Add AX to WORD stock.
            code.Label(next);
        }

        private static void AddFoodOption(Code code, uint containerRva, int optionIndex,
            FoodOption option, string next)
        {
            EmitParameterAndResourceGuards(code, containerRva, optionIndex,
                option.ResourceId, next);
            code.Emit("0F B7 51"); code.Emit(option.CursorOffset); // EDX = unsigned WORD stock.
            code.Emit("3B D5");
            code.Branch(0x83, next); // Never lower stock already above the shared target.
            code.Emit("85 DB");
            code.Branch(0x8E, next);
            code.Emit("8B C5 2B C2"); // EAX = target - current stock.
            code.Emit("3B C3");
            code.Branch(0x86, "food-delta-ready-" + next);
            code.Emit("8B C3");
            code.Label("food-delta-ready-" + next);
            code.Emit("66 01 41"); code.Emit(option.CursorOffset);
            code.Emit("29 C3"); // Consume only the actual added amount from shared room.
            code.Label(next);
        }

        private static void EmitRemainingCapacity(Code code, string noRoom, string labelSuffix)
        {
            // FUN_004FF7B0(index) sums the active food list as WORDs from the real row.
            // Derive index from the row + 0x4E cursor without changing ECX.
            code.Emit("51 8B C1 2D"); code.Dword(FirstTaxCursorAddress);
            code.Emit("31 D2 B9"); code.Dword(HousingRecordStride);
            code.Emit("F7 F1 50");
            code.Call(TotalHousingStockLookupRva);
            code.Emit("83 C4 04 59 85 C0");
            code.Branch(0x88, noRoom); // Signed-stock overflow/high values: do not write.

            // Row WORD +0x1C is the original aggregate cap factor. Only zero
            // selects the engine's fixed 0x50 total fallback; negative factors
            // produce no valid delivery capacity in the original path.
            code.Emit("0F BF 51 CE 85 D2");
            string capDefault = "total-cap-default-" + labelSuffix;
            string capReady = "total-cap-ready-" + labelSuffix;
            code.Branch(0x84, capDefault);
            code.Branch(0x8C, noRoom);
            code.Emit("89 D7 01 FF"); // EDI = 2 * positive row cap factor.
            code.Jump(capReady);
            code.Label(capDefault);
            code.Emit("BF 50 00 00 00");
            code.Label(capReady);
            code.Emit("3B C7");
            code.Branch(0x83, noRoom); // Current total >= cap.
            code.Emit("89 FB 2B D8"); // EBX = remaining food capacity.
        }

        private static void EmitModelRequirementCall(Code code, int requirementId,
            bool useDeliveryRank, string labelPrefix)
        {
            code.Emit("51"); // Preserve the row cursor across the original helper.
            code.Emit("6A"); code.Emit(requirementId);
            code.Emit("0F BF 41 C4"); // EAX = sign-extended WORD row variant (+0x12).
            if (useDeliveryRank)
            {
                string ready = "model-rank-ready-" + labelPrefix;
                code.Emit("83 F8 0C");
                code.Branch(0x84, ready); // Original delivery preserves variant 12.
                code.Emit("83 F8 06");
                code.Branch(0x84, ready); // Original delivery preserves variant 6.
                code.Emit("40"); // Otherwise the delivery table advances one rank.
                code.Label(ready);
            }
            code.Emit("50");
            code.Call(ModelRequirementLookupRva);
            code.Emit("83 C4 08 59");
        }

        private static void EmitParameterAndResourceGuards(Code code, uint containerRva,
            int optionIndex, int resourceId, string next)
        {
            EmitParameterGuard(code, containerRva, optionIndex, next);
            EmitResourceGuard(code, resourceId, next);
        }

        private static void EmitParameterGuard(Code code, uint containerRva, int optionIndex, string next)
        {
            code.Emit("80 3D");
            code.Dword(checked(ImageBase + containerRva + (uint)ParameterStart + (uint)optionIndex));
            code.Emit(1);
            code.Branch(0x85, next);
        }

        private static void EmitResourceGuard(Code code, int resourceId, string target)
        {
            code.Emit("80 3D");
            code.Dword(checked(ResourceAvailabilityBase + (uint)resourceId));
            code.Emit(1);
            code.Branch(0x85, target);
        }

        private static void EmitMountResourceGuard(Code code, string next)
        {
            string alternateCulture = "mount-alternate-culture-" + next;
            string resourceReady = "mount-resource-ready-" + next;

            // The original selector clobbers ECX, which still holds the tax cursor.
            // Preserve it, pass the original selector argument, and restore the stack.
            code.Emit("51 6A 00");
            code.Call(MountCultureSelectorRva);
            code.Emit("83 C4 04 59 84 C0");
            code.Branch(0x85, alternateCulture);

            EmitResourceGuard(code, 15, next);
            code.Jump(resourceReady);
            code.Label(alternateCulture);
            EmitResourceGuard(code, 22, next);
            code.Label(resourceReady);
        }

        private static void EmitAdvancedGuard(Code code, string next)
        {
            code.Emit("66 83 79 C2"); code.Emit(AdvancedHousingType);
            code.Branch(0x82, next); // Raw housing type is a WORD at row + 0x10.
        }

        private static void ValidateAllocation()
        {
            int[][] ranges =
            {
                new[] { CodeStart, checked(CodeStart + CodeLength) },
                new[] { ParameterStart, checked(ParameterStart + options.Count) }
            };
            if (CodeStart != RegionStart || ranges.Any(range =>
                range[0] < RegionStart || range[1] > RegionEnd))
                throw new InvalidOperationException("住宅目录分配超出固定住宅容器区域。");
            for (int left = 0; left < ranges.Length; left++)
                for (int right = left + 1; right < ranges.Length; right++)
                    if (Math.Max(ranges[left][0], ranges[right][0]) < Math.Min(ranges[left][1], ranges[right][1]))
                        throw new InvalidOperationException("住宅目录参数/代码分配范围重叠。");
        }

        private static byte[] Hex(string value)
        {
            return value.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(part => Byte.Parse(part, System.Globalization.NumberStyles.HexNumber)).ToArray();
        }

        private sealed class Code
        {
            private readonly uint origin;
            private readonly List<byte> bytes = new List<byte>();
            private readonly Dictionary<string, int> labels = new Dictionary<string, int>(StringComparer.Ordinal);
            private readonly List<Tuple<int, byte, string>> branches = new List<Tuple<int, byte, string>>();
            private readonly List<Tuple<int, uint>> jumps = new List<Tuple<int, uint>>();
            private readonly List<Tuple<int, uint>> calls = new List<Tuple<int, uint>>();

            internal Code(uint origin) { this.origin = origin; }

            internal void Emit(string value) { bytes.AddRange(Hex(value)); }

            internal void Emit(byte[] value) { bytes.AddRange(value); }

            internal void Emit(int value)
            {
                if (value < 0 || value > 0xFF) throw new ArgumentOutOfRangeException("value");
                bytes.Add((byte)value);
            }

            internal void Word(int value)
            {
                if (value < 0 || value > 0xFFFF) throw new ArgumentOutOfRangeException("value");
                bytes.Add((byte)(value & 0xFF));
                bytes.Add((byte)((value >> 8) & 0xFF));
            }

            internal void Dword(uint value) { bytes.AddRange(BitConverter.GetBytes(value)); }

            internal void Branch(byte condition, string target)
            {
                bytes.Add(0x0F); bytes.Add(condition);
                branches.Add(Tuple.Create(bytes.Count, condition, target));
                bytes.AddRange(new byte[4]);
            }

            internal void Jump(uint target)
            {
                bytes.Add(0xE9);
                jumps.Add(Tuple.Create(bytes.Count, target));
                bytes.AddRange(new byte[4]);
            }

            internal void Jump(string target)
            {
                bytes.Add(0xE9);
                int displacementOffset = bytes.Count;
                bytes.AddRange(new byte[4]);
                // The local-label target is stored as a negative unsigned sentinel
                // only in this overload's side table.
                stringJumps.Add(Tuple.Create(displacementOffset, target));
            }

            private readonly List<Tuple<int, string>> stringJumps = new List<Tuple<int, string>>();

            internal void Call(uint target)
            {
                bytes.Add(0xE8);
                calls.Add(Tuple.Create(bytes.Count, target));
                bytes.AddRange(new byte[4]);
            }

            internal void Label(string name)
            {
                if (labels.ContainsKey(name)) throw new InvalidOperationException("住宅机器码标签重复：" + name);
                labels.Add(name, bytes.Count);
            }

            internal byte[] Finish(int slotLength)
            {
                foreach (Tuple<int, byte, string> branch in branches)
                {
                    int target;
                    if (!labels.TryGetValue(branch.Item3, out target))
                        throw new InvalidOperationException("住宅机器码标签不存在：" + branch.Item3);
                    PatchDword(branch.Item1, checked(target - (branch.Item1 + 4)));
                }
                foreach (Tuple<int, string> jump in stringJumps)
                {
                    int target;
                    if (!labels.TryGetValue(jump.Item2, out target))
                        throw new InvalidOperationException("住宅机器码标签不存在：" + jump.Item2);
                    PatchDword(jump.Item1, checked(target - (jump.Item1 + 4)));
                }
                foreach (Tuple<int, uint> jump in jumps)
                    PatchDword(jump.Item1, Relative(jump.Item1 + 4, jump.Item2));
                foreach (Tuple<int, uint> call in calls)
                    PatchDword(call.Item1, Relative(call.Item1 + 4, call.Item2));
                if (bytes.Count > slotLength) throw new InvalidOperationException("住宅机器码超出登记槽。");
                return bytes.ToArray();
            }

            private int Relative(int nextOffset, uint target)
            {
                long displacement = (long)target - ((long)origin + nextOffset);
                if (displacement < int.MinValue || displacement > int.MaxValue)
                    throw new OverflowException("住宅机器码相对跳转超出 x86 范围。");
                return (int)displacement;
            }

            private void PatchDword(int offset, int value)
            {
                byte[] encoded = BitConverter.GetBytes(value);
                for (int index = 0; index < encoded.Length; index++) bytes[offset + index] = encoded[index];
            }
        }
    }
}
