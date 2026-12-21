using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;

namespace ZeusTweaker
{
    /// <summary>
    /// Independently switchable F06 production paths and confirmed F07 single-input
    /// stock paths whose original consumption and output chains have been confirmed.
    /// </summary>
    internal static class IndustrySupplyPatchCatalog
    {
        internal const string FastMintId = "production-fast-mint";
        internal const string FastMarbleId = "production-fast-marble";
        internal const string FastLumberId = "production-fast-lumber";
        internal const string FastWineryId = "production-fast-winery";
        internal const string FastOilPressId = "production-fast-oil-press";
        internal const string FastSculptorId = "production-fast-sculptor";
        internal const string FastArmorId = "production-fast-armor";
        internal const string FastChariotId = "production-fast-chariot";
        internal const string FastBlackMarbleId = "production-fast-black-marble";
        internal const string FastFarmId = "production-fast-farm";
        internal const string FastStudId = "production-fast-stud";
        internal const string FastGardenerId = "production-fast-gardener";
        internal const string FastOrangeId = "production-fast-orange";
        internal const string InputWineryId = "industry-input-winery";
        internal const string InputOilPressId = "industry-input-oil-press";
        internal const string InputSculptorId = "industry-input-sculptor";
        internal const string InputArmoryId = "industry-input-armory";
        internal const string InputStudId = "industry-input-stud";
        internal const string InputChariotId = "industry-input-chariot";
        internal const string InputMintId = "industry-input-mint";
        internal const string InputMarbleId = "industry-input-marble";
        internal const string InputLumberId = "industry-input-lumber";
        internal const string InputBlackMarbleId = "industry-input-black-marble";

        internal const string DispatchComponentId = "internal-industry-dispatch";
        internal const string FarmComponentId = "internal-industry-farm-maturity";
        internal const string StudComponentId = "internal-industry-stud-date";
        internal const string OrchardComponentId = "internal-industry-orchard";

        internal const int ParameterStart = 0x1800;
        internal const int DispatchCodeStart = 0x1900;
        internal const int DispatchCodeLength = 0x300;
        internal const int FarmCodeStart = 0x1C00;
        internal const int FarmCodeLength = 0x80;
        internal const int StudCodeStart = 0x1C80;
        internal const int StudCodeLength = 0x80;
        internal const int AdditionalDispatchCodeStart = 0x1D00;
        internal const int AdditionalDispatchCodeLength = 0x200;
        // New slots were zero/unallocated in 0.7; all existing recipes stay byte-identical.
        private const int OrchardTypeCodeStart = 0x1840;
        private const int OrchardTypeCodeLength = 0xC0;
        private const int OrchardMatureCodeStart = 0x1F00;
        private const int OrchardMatureCodeLength = 0x100;
        private const int OrchardTendCodeStart = 0x2320;
        private const int OrchardHarvestCodeStart = 0x2390;
        private const int OrchardWaitCodeLength = 0x70;
        private const int OrchardGuardCodeStart = 0x2600;
        private const int OrchardGuardCodeLength = 0x100;

        private const int LegacyOptionCount = 15;
        private const int AdditionalParameterStart = 0x1810;

        private const int DispatchHook = 0x8744A;
        private const int FarmHook = 0xA9A4D;
        private const int StudHook = 0x90BC9;

        private static readonly IList<Option> options = new List<Option>
        {
            new Option(FastMintId, "铸币场快速生产", "缩短生产进度；原料、雇工与产出仍由原版流程处理。关闭后恢复原版速度。"),
            new Option(FastMarbleId, "石料加工场快速生产", "缩短生产进度；采集、人员和库存变化仍走原版流程。关闭后恢复原版速度。"),
            new Option(FastLumberId, "伐木场快速生产", "缩短生产进度；人员和木材库存变化仍走原版流程。关闭后恢复原版速度。"),
            new Option(FastWineryId, "酒坊快速生产", "缩短生产进度；原料、雇工与产出仍由原版流程处理。关闭后恢复原版速度。"),
            new Option(FastOilPressId, "油坊快速生产", "缩短生产进度；原料、雇工与产出仍由原版流程处理。关闭后恢复原版速度。"),
            new Option(FastSculptorId, "铸像场快速生产", "缩短生产进度；原料、雇工与产出仍由原版流程处理。关闭后恢复原版速度。"),
            new Option(FastArmorId, "防具铺快速生产", "缩短生产进度；原料、雇工与产出仍由原版流程处理。关闭后恢复原版速度。"),
            new Option(FastChariotId, "战车厂快速生产", "缩短生产进度；不改变住宅战车供应，人员和产出仍走原版流程。"),
            new Option(FastBlackMarbleId, "黑色大理石加工场快速生产", "缩短生产进度；原料、雇工与产出仍由原版流程处理。关闭后恢复原版速度。"),
            new Option(FastFarmId, "农田快速成熟", "让小麦、洋葱和胡萝卜农田更快成熟；不影响葡萄藤、橄榄树和果树。"),
            new Option(FastStudId, "马场快速生产", "跳过马场生产的特定日期门槛；饲料、人员和产出仍走原版流程。"),
            new Option(InputWineryId, "酒坊原料自动补充", "库存低于 300 时补至 300；更高库存保持原值。关闭后停止自动补充，每批扣料、雇工和产出仍走原版流程。"),
            new Option(InputOilPressId, "油坊原料自动补充", "库存低于 300 时补至 300；更高库存保持原值。关闭后停止自动补充，每批扣料、雇工和产出仍走原版流程。"),
            new Option(InputSculptorId, "铸像场原料自动补充", "库存低于 400 时补至 400；更高库存保持原值。关闭后停止自动补充，每批扣料、雇工和产出仍走原版流程。"),
            new Option(InputArmoryId, "防具铺原料自动补充", "库存低于 300 时补至 300；更高库存保持原值。关闭后停止自动补充，每批扣料、雇工和产出仍走原版流程。"),
            new Option(InputStudId, "马场原料自动补充", "库存低于 300 时补至 300；更高库存保持原值。关闭后停止自动补充，马匹生产、人员和停工仍走原版流程。"),
            new Option(InputChariotId, "战车厂原料自动补充", "库存低于 300 时补至 300；更高库存保持原值。关闭后停止自动补充，战车生产、人员和停工仍走原版流程。"),
            new Option(InputMintId, "铸币场原料自动补充", "库存低于 300 时补至 300；更高库存保持原值。关闭后停止自动补充，原版配方和产出仍走原版流程。"),
            new Option(InputMarbleId, "石料加工场原料自动补充", "库存低于 300 时补至 300；更高库存保持原值。关闭后停止自动补充，原版配方和产出仍走原版流程。"),
            new Option(InputLumberId, "伐木场原料自动补充", "库存低于 300 时补至 300；更高库存保持原值。关闭后停止自动补充，原版配方和产出仍走原版流程。"),
            new Option(InputBlackMarbleId, "黑色大理石加工场原料自动补充", "库存低于 300 时补至 300；更高库存保持原值。关闭后停止自动补充，原版配方和产出仍走原版流程。"),
            new Option(FastGardenerId, "园丁小屋快速生产", "缩短葡萄藤、橄榄树的养护与采收等待，在真实养护完成后提前成熟；仍需实际植物、工人及正常返程运输。原季节清理保留，关闭不回溯已成熟或采收状态。"),
            new Option(FastOrangeId, "橙园工舍快速生产", "缩短橙树的养护与采收等待，在真实养护完成后提前成熟；仍需实际植物、工人及正常返程运输。原季节清理保留，关闭不回溯已成熟或采收状态。")
        }.AsReadOnly();

        private static readonly InputRule[] inputRules =
        {
            new InputRule(InputWineryId, 53, 4, 300, null),
            new InputRule(InputOilPressId, 54, 5, 300, null),
            new InputRule(InputSculptorId, 55, 3, 400, null),
            new InputRule(InputArmoryId, 135, 3, 300, null),
            new InputRule(InputStudId, 133, 1, 300, null),
            new InputRule(InputChariotId, 212, 2, 300, null),
            new InputRule(InputMintId, 48, null, 300, 0),
            new InputRule(InputMarbleId, 49, null, 300, 0x0B),
            new InputRule(InputLumberId, 51, null, 300, 0x09),
            new InputRule(InputBlackMarbleId, 213, null, 300, 0x10)
        };

        private static readonly IDictionary<string, string[]> componentDependencies =
            new ReadOnlyDictionary<string, string[]>(new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                { DispatchComponentId, new[] { FastMintId, FastMarbleId, FastLumberId, FastWineryId,
                    FastOilPressId, FastSculptorId, FastArmorId, FastChariotId, FastBlackMarbleId,
                    InputWineryId, InputOilPressId, InputSculptorId, InputArmoryId, InputStudId,
                    InputChariotId, InputMintId, InputMarbleId, InputLumberId, InputBlackMarbleId } },
                { FarmComponentId, new[] { FastFarmId } },
                { StudComponentId, new[] { FastStudId } },
                { OrchardComponentId, new[] { FastGardenerId, FastOrangeId } }
            });

        private static readonly Option[] dispatchOptions = options.Take(9).ToArray();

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

        private sealed class InputRule
        {
            internal string OptionId { get; private set; }
            internal int RawType { get; private set; }
            internal int? InputClass { get; private set; }
            internal int Target { get; private set; }
            internal int? OutputSelectorByte { get; private set; }

            internal InputRule(string optionId, int rawType, int? inputClass, int target,
                int? outputSelectorByte)
            {
                OptionId = optionId;
                RawType = rawType;
                InputClass = inputClass;
                Target = target;
                OutputSelectorByte = outputSelectorByte;
            }
        }

        internal static IList<Option> Options { get { return options; } }
        internal static IDictionary<string, string[]> ComponentDependencies { get { return componentDependencies; } }

        internal static bool IsCandidateId(string id)
        {
            return options.Any(option => String.Equals(option.Id, id, StringComparison.Ordinal));
        }

        internal static bool IsLegacyDispatchCompatible(IDictionary<string, ExecutablePatchState> states,
            byte[] bytes, GameVersionFamily family)
        {
            int raw = checked((int)(family == GameVersionFamily.EngGog
                ? PeSectionService.EngGogContainerFileOffset : PeSectionService.ChineseCompactContainerFileOffset));
            // beta8 already implements the extra inputs; only beta7 has a zero helper.
            if (bytes.Skip(raw + AdditionalDispatchCodeStart).Take(AdditionalDispatchCodeLength).Any(value => value != 0))
                return true;
            return inputRules.Skip(4).All(rule =>
                states[rule.OptionId] != ExecutablePatchState.Applied);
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
                definitions.Add(CreateParameter(options[index], ParameterOffset(index), containerRaw));

            definitions.Add(CreateDispatchComponent(containerRva, containerRaw));
            definitions.Add(CreateFarmComponent(containerRva, containerRaw));
            definitions.Add(CreateStudComponent(containerRva, containerRaw));
            definitions.Add(CreateOrchardComponent(containerRva, containerRaw));
            return definitions;
        }

        private static ExecutablePatchDefinition CreateOrchardComponent(uint rva, uint raw)
        {
            const int tendHook = 0xAEE63, harvestHook = 0xAEF62, matureHook = 0xAB75C;
            byte[] wait = Hex("66 C7 81 BE D7 DB 00 CC 00");
            byte[] clearLink = Hex("66 C7 81 82 E6 92 00 00 00");
            return CreateComponent(OrchardComponentId, "园丁与橙园快产组件",
                ExecutablePatchRange.Create(tendHook, wait, PeSectionService.JumpWithPadding(
                    tendHook, rva + OrchardTendCodeStart, wait.Length)),
                ExecutablePatchRange.Create(harvestHook, wait, PeSectionService.JumpWithPadding(
                    harvestHook, rva + OrchardHarvestCodeStart, wait.Length)),
                ExecutablePatchRange.Create(matureHook, clearLink, PeSectionService.JumpWithPadding(
                    matureHook, rva + OrchardMatureCodeStart, clearLink.Length)),
                CodeRange(raw, OrchardTypeCodeStart, OrchardTypeCodeLength, CreateOrchardTypeCode(rva)),
                CodeRange(raw, OrchardGuardCodeStart, OrchardGuardCodeLength, CreateOrchardGuardCode(rva)),
                CodeRange(raw, OrchardMatureCodeStart, OrchardMatureCodeLength, CreateOrchardMatureCode(rva)),
                CodeRange(raw, OrchardTendCodeStart, OrchardWaitCodeLength,
                    CreateOrchardWaitCode(rva, OrchardTendCodeStart, tendHook, 8)),
                CodeRange(raw, OrchardHarvestCodeStart, OrchardWaitCodeLength,
                    CreateOrchardWaitCode(rva, OrchardHarvestCodeStart, harvestHook, 12)));
        }

        // Called inside PUSHAD/PUSHFD wrappers. ESI=worker byte offset, EDI=plant
        // byte offset, EDX=home byte offset, EAX=1 only for the enabled matching pair.
        private static byte[] CreateOrchardGuardCode(uint rva)
        {
            Code c = new Code(rva + OrchardGuardCodeStart);
            c.Emit("A1 EC 57 EF 00 48 3D CE 07 00 00"); // free pool: worker IDs 1..1999
            c.Branch(0x87, "reject");
            c.Emit("40 69 F0 84 01 00 00");
            c.Emit("80 BE 96 D7 DB 00 01"); c.Branch(0x85, "reject");
            c.Emit("80 BE 97 D7 DB 00 05"); c.Branch(0x85, "reject");
            c.Emit("0F BF 9E E2 D7 DB 00 85 DB"); c.Branch(0x8E, "reject");
            c.Emit("3B 1D F8 EB 91 00"); c.Branch(0x8F, "reject");
            c.Emit("69 D3 18 01 00 00 80 BA 58 E6 92 00 01"); c.Branch(0x85, "reject");
            c.Emit("0F BF 8E E6 D7 DB 00 85 C9"); c.Branch(0x8E, "reject");
            c.Emit("3B 0D F8 EB 91 00"); c.Branch(0x8F, "reject");
            c.Emit("69 F9 18 01 00 00 80 BF 58 E6 92 00 01"); c.Branch(0x85, "reject");
            c.Emit("66 39 87 82 E6 92 00"); c.Branch(0x85, "reject");
            c.Jump(rva + OrchardTypeCodeStart);
            c.Label("reject"); c.Emit("33 C0 C3");
            return c.Finish(OrchardGuardCodeLength);
        }

        private static byte[] CreateOrchardTypeCode(uint rva)
        {
            Code c = new Code(rva + OrchardTypeCodeStart);
            c.Emit("66 83 BA 68 E6 92 00 25"); c.Branch(0x84, "gardener");
            c.Emit("66 81 BA 68 E6 92 00 D6 00"); c.Branch(0x85, "reject");
            c.Emit("66 81 BF 68 E6 92 00 D9 00"); c.Branch(0x85, "reject");
            c.Emit("80 3D"); c.Dword(0x400000 + rva + (uint)ParameterOffset(OptionIndex(FastOrangeId)));
            c.Emit("01"); c.Branch(0x85, "reject"); c.JumpLabel("accept");
            c.Label("gardener");
            c.Emit("66 83 BF 68 E6 92 00 23"); c.Branch(0x84, "garden-option");
            c.Emit("66 83 BF 68 E6 92 00 24"); c.Branch(0x85, "reject");
            c.Label("garden-option");
            c.Emit("80 3D"); c.Dword(0x400000 + rva + (uint)ParameterOffset(OptionIndex(FastGardenerId)));
            c.Emit("01"); c.Branch(0x85, "reject");
            c.Label("accept"); c.Emit("B8 01 00 00 00 C3");
            c.Label("reject"); c.Emit("33 C0 C3");
            return c.Finish(OrchardTypeCodeLength);
        }

        private static byte[] CreateOrchardWaitCode(uint rva, int slot, uint hook, int state)
        {
            Code c = new Code(rva + (uint)slot);
            c.Emit("9C 60"); c.Call(rva + OrchardGuardCodeStart);
            c.Emit("85 C0"); c.Branch(0x84, "original");
            c.Emit("3B 74 24 18"); c.Branch(0x85, "original"); // saved ECX must be this worker
            c.Emit("80 BE C0 D7 DB 00"); c.Emit(state.ToString("X2")); c.Branch(0x85, "original");
            c.Emit("66 C7 86 BE D7 DB 00 01 00 61 9D"); // positive wait: next tick completes normally
            c.Jump(hook + 9);
            c.Label("original"); c.Emit("61 9D 66 C7 81 BE D7 DB 00 CC 00"); c.Jump(hook + 9);
            return c.Finish(OrchardWaitCodeLength);
        }

        private static byte[] CreateOrchardMatureCode(uint rva)
        {
            Code c = new Code(rva + OrchardMatureCodeStart);
            c.Emit("9C 60"); c.Call(rva + OrchardGuardCodeStart);
            c.Emit("85 C0"); c.Branch(0x84, "original");
            c.Emit("3B 7C 24 18"); c.Branch(0x85, "original"); // saved ECX is the just-tended plant
            c.Emit("3B 74 24 1C"); c.Branch(0x85, "original"); // saved EAX is the actual worker offset
            c.Emit("80 BE C0 D7 DB 00 06"); c.Branch(0x85, "original");
            c.Emit("66 81 BF AC E6 92 00 80 07"); c.Branch(0x87, "original");
            c.Emit("66 C7 87 AC E6 92 00 80 07 80 8F 0F E7 92 00 80");
            c.Label("original"); c.Emit("61 9D 66 C7 81 82 E6 92 00 00 00");
            c.Jump(0xAB765);
            return c.Finish(OrchardMatureCodeLength);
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

        private static ExecutablePatchDefinition CreateDispatchComponent(uint containerRva, uint containerRaw)
        {
            byte[] original = Hex("8A 88 7C 75 48 00");
            byte[] code = CreateDispatchCode(containerRva, DispatchCodeStart);
            byte[] hook = PeSectionService.JumpWithPadding(DispatchHook,
                checked(containerRva + DispatchCodeStart), original.Length);
            ExecutablePatchRange hookRange = ExecutablePatchRange.Create(DispatchHook, original, hook);
            ExecutablePatchRange codeRange = CodeRange(containerRaw, DispatchCodeStart, DispatchCodeLength, code);
            ExecutablePatchRange additionalCodeRange = CodeRange(containerRaw,
                AdditionalDispatchCodeStart, AdditionalDispatchCodeLength,
                CreateAdditionalInputCode(containerRva, AdditionalDispatchCodeStart));
            ExecutablePatchDefinition definition = CreateComponent(DispatchComponentId, "产业公共快产分发组件",
                hookRange, codeRange, additionalCodeRange);

            byte[] beta7Code = CreateDispatchCode(containerRva, DispatchCodeStart, false);
            ExecutablePatchRange beta7CodeRange = CodeRange(containerRaw, DispatchCodeStart,
                DispatchCodeLength, beta7Code);
            ExecutablePatchRange beta7AdditionalCodeRange = CodeRange(containerRaw,
                AdditionalDispatchCodeStart, AdditionalDispatchCodeLength,
                new byte[AdditionalDispatchCodeLength]);
            ExecutablePatchVariant beta7 = ExecutablePatchVariant.Create("enabled", "beta7 已开启",
                hookRange, beta7CodeRange, beta7AdditionalCodeRange);
            ExecutablePatchVariant beta8 = ExecutablePatchVariant.Create("enabled", "beta8 已开启",
                hookRange, codeRange, CodeRange(containerRaw, AdditionalDispatchCodeStart,
                    AdditionalDispatchCodeLength, CreateAdditionalInputCode(containerRva, AdditionalDispatchCodeStart, false)));
            return definition.WithLegacyRecognition(beta7, beta8);
        }

        private static ExecutablePatchDefinition CreateFarmComponent(uint containerRva, uint containerRaw)
        {
            byte[] original = Hex("66 8B 04 CD 0E E7 92 00");
            byte[] code = CreateFarmCode(containerRva, FarmCodeStart);
            byte[] hook = PeSectionService.JumpWithPadding(FarmHook,
                checked(containerRva + FarmCodeStart), original.Length);
            return CreateComponent(FarmComponentId, "农田成熟组件",
                ExecutablePatchRange.Create(FarmHook, original, hook),
                CodeRange(containerRaw, FarmCodeStart, FarmCodeLength, code));
        }

        private static ExecutablePatchDefinition CreateStudComponent(uint containerRva, uint containerRaw)
        {
            byte[] original = Hex("83 3D 0C EC 91 00 0F 0F 85 DE 02 00 00");
            byte[] code = CreateStudCode(containerRva, StudCodeStart);
            byte[] hook = PeSectionService.JumpWithPadding(StudHook,
                checked(containerRva + StudCodeStart), original.Length);
            return CreateComponent(StudComponentId, "马场日期门槛组件",
                ExecutablePatchRange.Create(StudHook, original, hook),
                CodeRange(containerRaw, StudCodeStart, StudCodeLength, code));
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
            if (code.Length > length) throw new InvalidOperationException("产业代码超出登记槽：0x" + slot.ToString("X"));
            byte[] padded = code.Concat(Enumerable.Repeat((byte)0x90, length - code.Length)).ToArray();
            return ExecutablePatchRange.Create(checked((int)containerRaw + slot), new byte[length], padded);
        }

        private static byte[] CreateDispatchCode(uint containerRva, int codeOffset, bool includeNewDirectInputs = true)
        {
            Code code = new Code(checked(containerRva + (uint)codeOffset));
            code.Emit("9C 60 0F BF 86 68 E6 92 00"); // Preserve flags/registers; read raw building type.
            for (int index = 0; index < dispatchOptions.Length; index++)
            {
                Option option = dispatchOptions[index];
                int rawType = new[] { 48, 49, 51, 53, 54, 55, 135, 212, 213 }[index];
                int target = rawType == 48 ? 100 : 320;
                string next = "next-" + index;
                code.Emit("3D"); code.Dword(rawType); code.Branch(0x85, next);
                code.Emit("80 3D"); code.Dword(checked(0x400000 + containerRva + (uint)(ParameterStart + index)));
                code.Emit("01"); code.Branch(0x85, next);
                code.Emit("66 C7 86 AC E6 92 00"); code.Word(target);
                code.Label(next);
            }
            int directInputCount = includeNewDirectInputs ? 6 : 4;
            for (int index = 0; index < directInputCount; index++)
            {
                string next = "input-next-" + index;
                InputRule rule = inputRules[index];
                int parameterIndex = OptionIndex(rule.OptionId);
                code.Emit("3D"); code.Dword(rule.RawType); code.Branch(0x85, next);
                if (rule.InputClass.HasValue)
                {
                    code.Emit("66 81 BE 6A E6 92 00"); code.Word(rule.InputClass.Value);
                    code.Branch(0x85, next);
                }
                else
                {
                    code.Emit("80 BE 9B E6 92 00"); code.Emit(rule.OutputSelectorByte.Value.ToString("X2"));
                    code.Branch(0x85, next);
                }
                code.Emit("80 3D"); code.Dword(checked(0x400000 + containerRva +
                    (uint)ParameterOffset(parameterIndex)));
                code.Emit("01"); code.Branch(0x85, next);
                code.Emit("66 81 BE 94 E6 92 00"); code.Word(rule.Target);
                code.Branch(0x8D, next); // JGE: preserve inventory already at or above the target.
                code.Emit("66 C7 86 94 E6 92 00"); code.Word(rule.Target);
                code.Label(next);
            }
            if (includeNewDirectInputs) code.Call(checked(containerRva + AdditionalDispatchCodeStart));
            code.Emit("61 9D 8A 88 7C 75 48 00"); // Restore dispatch context and replay displaced MOV.
            code.Jump(DispatchHook + 6);
            return code.Finish(DispatchCodeLength);
        }

        private static byte[] CreateAdditionalInputCode(uint containerRva, int codeOffset, bool guardFastInputs = true)
        {
            Code code = new Code(checked(containerRva + (uint)codeOffset));
            for (int index = 6; index < inputRules.Length; index++)
            {
                InputRule rule = inputRules[index];
                string next = "additional-input-next-" + index;
                int parameterIndex = OptionIndex(rule.OptionId);
                code.Emit("3D"); code.Dword(rule.RawType); code.Branch(0x85, next);
                code.Emit("80 BE 9B E6 92 00"); code.Emit(rule.OutputSelectorByte.Value.ToString("X2"));
                code.Branch(0x85, next);
                code.Emit("80 3D"); code.Dword(checked(0x400000 + containerRva +
                    (uint)ParameterOffset(parameterIndex)));
                code.Emit("01"); code.Branch(0x85, next);
                code.Emit("66 81 BE 94 E6 92 00"); code.Word(rule.Target);
                code.Branch(0x8D, next);
                code.Emit("66 C7 86 94 E6 92 00"); code.Word(rule.Target);
                code.Label(next);
            }
            if (guardFastInputs)
            {
                // The dispatcher runs before the original completion test. Forcing progress
                // without a whole input batch lets its WORD subtraction wrap around.
                // Refill first, then inhibit only the selected fast processor when short.
                int[] rawTypes = { 53, 54, 55, 135 };
                for (int index = 0; index < rawTypes.Length; index++)
                {
                    string next = "fast-input-next-" + index;
                    code.Emit("3D"); code.Dword(rawTypes[index]); code.Branch(0x85, next);
                    code.Emit("80 3D"); code.Dword(checked(0x400000 + containerRva +
                        (uint)(ParameterStart + 3 + index)));
                    code.Emit("01"); code.Branch(0x85, "return");
                    code.JumpLabel("fast-input-check");
                    code.Label(next);
                }
                code.JumpLabel("return");
                code.Label("fast-input-check");
                code.Emit("66 83 BE 6A E6 92 00 00"); code.Branch(0x84, "return");
                code.Emit("3D 37 00 00 00"); code.Branch(0x84, "sculptor-stock");
                code.Emit("66 83 BE 94 E6 92 00 64"); code.Branch(0x8D, "return");
                code.JumpLabel("short-stock");
                code.Label("sculptor-stock");
                code.Emit("66 81 BE 94 E6 92 00 90 01"); code.Branch(0x8D, "return");
                code.Label("short-stock");
                code.Emit("66 C7 86 AC E6 92 00 00 00");
                code.Label("return");
            }
            code.Emit("C3");
            return code.Finish(AdditionalDispatchCodeLength);
        }

        private static byte[] CreateFarmCode(uint containerRva, int codeOffset)
        {
            uint parameter = checked(0x400000 + containerRva + (uint)(ParameterStart + 9));
            Code code = new Code(checked(containerRva + (uint)codeOffset));
            code.Emit("50 9C 0F BF 04 CD 68 E6 92 00"); // Preserve EAX/flags; classify this field's actual owner.
            code.Emit("3D 1F 00 00 00"); code.Branch(0x84, "farm-type");
            code.Emit("3D 20 00 00 00"); code.Branch(0x84, "farm-type");
            code.Emit("3D 21 00 00 00"); code.Branch(0x85, "restore");
            code.Label("farm-type");
            code.Emit("80 3D"); code.Dword(parameter); code.Emit("01"); code.Branch(0x85, "restore");
            code.Emit("66 C7 04 CD AC E6 92 00 80 07"); // production progress[index] = 1920
            code.Emit("80 0C CD 0F E7 92 00 80");       // maturity[index] |= 0x80
            code.Label("restore");
            code.Emit("9D 58 66 8B 04 CD 0E E7 92 00"); // Restore state and replay original MOV.
            code.Jump(FarmHook + 8);
            return code.Finish(FarmCodeLength);
        }

        private static byte[] CreateStudCode(uint containerRva, int codeOffset)
        {
            uint parameter = checked(0x400000 + containerRva + (uint)(ParameterStart + 10));
            Code code = new Code(checked(containerRva + (uint)codeOffset));
            code.Emit("9C 80 3D"); code.Dword(parameter); code.Emit("01");
            code.Branch(0x85, "original-date");
            // The surrounding routine is the type-133 horse-ranch path. Keep the guard explicit.
            code.Emit("66 81 BE 68 E6 92 00 85 00"); code.Branch(0x85, "original-date");
            code.Emit("9D"); code.Jump(StudHook + 13);
            code.Label("original-date");
            code.Emit("9D 83 3D 0C EC 91 00 0F");
            code.JumpConditional(0x85, 0x90EB4);
            code.Jump(StudHook + 13);
            return code.Finish(StudCodeLength);
        }

        private static void ValidateAllocation()
        {
            int regionStart = PeSectionService.IndustryRegionStart;
            int regionEnd = PeSectionService.IndustryRegionEnd;
            int[][] ranges =
            {
                new[] { ParameterStart, checked(ParameterStart + LegacyOptionCount) },
                new[] { AdditionalParameterStart, checked(AdditionalParameterStart + options.Count - LegacyOptionCount) },
                new[] { DispatchCodeStart, checked(DispatchCodeStart + DispatchCodeLength) },
                new[] { FarmCodeStart, checked(FarmCodeStart + FarmCodeLength) },
                new[] { StudCodeStart, checked(StudCodeStart + StudCodeLength) },
                new[] { AdditionalDispatchCodeStart, checked(AdditionalDispatchCodeStart + AdditionalDispatchCodeLength) },
                new[] { OrchardTypeCodeStart, OrchardTypeCodeStart + OrchardTypeCodeLength },
                new[] { OrchardGuardCodeStart, OrchardGuardCodeStart + OrchardGuardCodeLength },
                new[] { OrchardMatureCodeStart, OrchardMatureCodeStart + OrchardMatureCodeLength },
                new[] { OrchardTendCodeStart, OrchardTendCodeStart + OrchardWaitCodeLength },
                new[] { OrchardHarvestCodeStart, OrchardHarvestCodeStart + OrchardWaitCodeLength }
            };
            if (ParameterStart != regionStart || ranges.Any(range => range[0] < regionStart || range[1] > regionEnd))
                throw new InvalidOperationException("产业目录分配超出 PeSectionService 行业区域。");
            for (int left = 0; left < ranges.Length; left++)
                for (int right = left + 1; right < ranges.Length; right++)
                    if (Math.Max(ranges[left][0], ranges[right][0]) < Math.Min(ranges[left][1], ranges[right][1]))
                        throw new InvalidOperationException("产业目录参数/代码分配范围重叠。");
        }

        private static int OptionIndex(string id)
        {
            for (int index = 0; index < options.Count; index++)
                if (String.Equals(options[index].Id, id, StringComparison.Ordinal)) return index;
            throw new InvalidOperationException("产业选项未登记参数位置：" + id);
        }

        private static int ParameterOffset(int optionIndex)
        {
            if (optionIndex < 0 || optionIndex >= options.Count)
                throw new ArgumentOutOfRangeException("optionIndex");
            return optionIndex < LegacyOptionCount
                ? checked(ParameterStart + optionIndex)
                : checked(AdditionalParameterStart + optionIndex - LegacyOptionCount);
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
            private readonly List<Tuple<int, byte, uint>> conditionalJumps = new List<Tuple<int, byte, uint>>();

            internal Code(uint origin) { this.origin = origin; }

            internal void Emit(string value) { bytes.AddRange(Hex(value)); }
            internal void Word(int value) { bytes.AddRange(BitConverter.GetBytes(checked((ushort)value))); }
            internal void Dword(int value) { bytes.AddRange(BitConverter.GetBytes(value)); }
            internal void Dword(uint value) { bytes.AddRange(BitConverter.GetBytes(value)); }

            internal void Label(string name)
            {
                if (labels.ContainsKey(name)) throw new InvalidOperationException("产业机器码标签重复：" + name);
                labels.Add(name, bytes.Count);
            }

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

            internal void Call(uint target)
            {
                bytes.Add(0xE8);
                jumps.Add(Tuple.Create(bytes.Count, target));
                bytes.AddRange(new byte[4]);
            }

            internal void JumpLabel(string target)
            {
                bytes.Add(0xE9);
                branches.Add(Tuple.Create(bytes.Count, (byte)0, target));
                bytes.AddRange(new byte[4]);
            }

            internal void JumpConditional(byte condition, uint target)
            {
                bytes.Add(0x0F); bytes.Add(condition);
                conditionalJumps.Add(Tuple.Create(bytes.Count, condition, target));
                bytes.AddRange(new byte[4]);
            }

            internal byte[] Finish(int slotLength)
            {
                foreach (Tuple<int, byte, string> branch in branches)
                {
                    int target;
                    if (!labels.TryGetValue(branch.Item3, out target))
                        throw new InvalidOperationException("产业机器码标签不存在：" + branch.Item3);
                    int displacement = checked(target - (branch.Item1 + 4));
                    PatchDword(branch.Item1, displacement);
                }
                foreach (Tuple<int, uint> jump in jumps)
                    PatchDword(jump.Item1, Relative(jump.Item1 + 4, jump.Item2));
                foreach (Tuple<int, byte, uint> jump in conditionalJumps)
                    PatchDword(jump.Item1, Relative(jump.Item1 + 4, jump.Item3));
                if (bytes.Count > slotLength) throw new InvalidOperationException("产业机器码超出登记槽。");
                return bytes.ToArray();
            }

            private int Relative(int nextOffset, uint target)
            {
                long displacement = (long)target - ((long)origin + nextOffset);
                if (displacement < int.MinValue || displacement > int.MaxValue)
                    throw new OverflowException("产业机器码相对跳转超出 x86 范围。");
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
