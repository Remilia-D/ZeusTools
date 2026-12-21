using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    /// <summary>
    /// Candidate F11/F12 rules backed by the two original request paths.
    /// The event flags/status are persistent game state; restoring these hooks
    /// does not attempt to undo changes already made to the current scenario.
    /// </summary>
    internal static class ResourceRequestPatchCatalog
    {
        internal const string GlobalResourceUnlockId = "global-resource-unlock";
        internal const string DiplomaticRequestAutocompleteId = "diplomatic-request-autocomplete";

        internal const int RegionStart = 0x2400;
        internal const int RegionEnd = 0x2800;
        internal const int GlobalResourceCodeStart = 0x2400;
        internal const int GlobalResourceCodeLength = 0x100;
        internal const int RequestStateCodeStart = 0x2500;
        internal const int RequestStateCodeLength = 0x80;
        internal const int RequestQuantityCodeStart = 0x2580;
        internal const int RequestQuantityCodeLength = 0x80;

        private const int GlobalResourceHook = 0x1BAB4E;
        private const int RequestRenumberHook = 0x6D54C;
        private const int RequestQuantityHook = 0x76FC3;
        private const uint ResourceAvailabilityBase = 0x00FE93EC;

        private static readonly Allocation[] allocations =
        {
            new Allocation(GlobalResourceCodeStart, GlobalResourceCodeLength),
            new Allocation(RequestStateCodeStart, RequestStateCodeLength),
            new Allocation(RequestQuantityCodeStart, RequestQuantityCodeLength)
        };

        internal static bool IsCandidateId(string id)
        {
            return String.Equals(id, GlobalResourceUnlockId, StringComparison.Ordinal) ||
                String.Equals(id, DiplomaticRequestAutocompleteId, StringComparison.Ordinal);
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
            return new[]
            {
                CreateGlobalResourceUnlock(containerRva, containerRaw),
                CreateDiplomaticRequestAutocomplete(containerRva, containerRaw)
            };
        }

        private static ExecutablePatchDefinition CreateGlobalResourceUnlock(uint containerRva, uint containerRaw)
        {
            byte[] original = Hex("8A 86 EC 93 FE 00");
            byte[] code = CreateGlobalResourceCode(checked(containerRva + GlobalResourceCodeStart));
            ExecutablePatchRange hook = ExecutablePatchRange.Create(GlobalResourceHook, original,
                PeSectionService.JumpWithPadding(GlobalResourceHook,
                    checked(containerRva + GlobalResourceCodeStart), original.Length));
            ExecutablePatchRange body = CodeRange(containerRaw, GlobalResourceCodeStart,
                GlobalResourceCodeLength, code);
            // Historical bytes remain recognized so unrelated edits and restores
            // stay safe. New choices may only return these ranges to original.
            ExecutablePatchRange[] originalRanges = new[] { hook, body }.Select(range =>
                ExecutablePatchRange.Create(range.FileOffset, range.OriginalBytes, range.OriginalBytes)).ToArray();
            return ExecutablePatchDefinition.CreateRecoveryOnly(GlobalResourceUnlockId,
                "旧版仓储货物种类解锁恢复", originalRanges,
                new[] { ExecutablePatchVariant.Create("enabled", "旧版已开启", hook, body) });
        }

        private static ExecutablePatchDefinition CreateDiplomaticRequestAutocomplete(uint containerRva,
            uint containerRaw)
        {
            byte[] stateOriginal = Hex("66 89 42 FE 8A 1A");
            byte[] stateCode = CreateRequestStateCode(checked(containerRva + RequestStateCodeStart));
            ExecutablePatchRange stateHook = ExecutablePatchRange.Create(RequestRenumberHook,
                stateOriginal, PeSectionService.JumpWithPadding(RequestRenumberHook,
                    checked(containerRva + RequestStateCodeStart), stateOriginal.Length));

            byte[] quantityOriginal = Hex("0F BF 46 0C 51");
            byte[] quantityCode = CreateRequestQuantityCode(checked(containerRva + RequestQuantityCodeStart));
            ExecutablePatchRange quantityHook = ExecutablePatchRange.Create(RequestQuantityHook,
                quantityOriginal, PeSectionService.JumpWithPadding(RequestQuantityHook,
                    checked(containerRva + RequestQuantityCodeStart), quantityOriginal.Length));

            return CreateVariantDefinition(DiplomaticRequestAutocompleteId, "自动完成物资请求",
                stateHook,
                quantityHook,
                CodeRange(containerRaw, RequestStateCodeStart, RequestStateCodeLength, stateCode),
                CodeRange(containerRaw, RequestQuantityCodeStart, RequestQuantityCodeLength, quantityCode));
        }

        private static ExecutablePatchDefinition CreateVariantDefinition(string id, string name,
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
                throw new InvalidOperationException("请求规则代码超出登记槽：0x" + slot.ToString("X"));
            byte[] padded = code.Concat(Enumerable.Repeat((byte)0x90, length - code.Length)).ToArray();
            return ExecutablePatchRange.Create(checked((int)containerRaw + slot), new byte[length], padded);
        }

        private static byte[] CreateGlobalResourceCode(uint origin)
        {
            Code code = new Code(origin);
            code.Emit("9C 60"); // Save EFLAGS and every general-purpose register.
            code.Emit("83 FE 01");
            code.Branch(0x8C, "replay-query"); // The original query walks valid IDs 1..22.
            code.Emit("83 FE 17");
            code.Branch(0x8D, "replay-query");

            code.Emit("B9 01 00 00 00"); // ECX = first real resource ID.
            code.Label("set-next-flag");
            code.Emit("C6 81");
            code.Dword(ResourceAvailabilityBase);
            code.Emit("01"); // byte [ResourceAvailabilityBase + ECX] = 1.
            code.Emit("41");
            code.Emit("83 F9 17");
            code.Branch(0x8C, "set-next-flag");

            code.Label("replay-query");
            code.Emit("61 9D");
            code.Emit("8A 86 EC 93 FE 00"); // Replay the overwritten original read.
            code.Jump(checked((uint)(GlobalResourceHook + 6)));
            return code.Finish(GlobalResourceCodeLength);
        }

        private static byte[] CreateRequestStateCode(uint origin)
        {
            Code code = new Code(origin);
            code.Emit("9C 60");
            code.Emit("80 3A 01");
            code.Branch(0x85, "replay-original"); // BYTE [row + 2] == 1.
            code.Emit("80 7A 2C 00");
            code.Branch(0x84, "replay-original"); // BYTE [row + 2E] timer is nonzero.
            code.Emit("80 7A 2E 00");
            code.Branch(0x85, "replay-original"); // BYTE [row + 30] state is zero.
            code.Emit("66 83 7A 2E 00");
            code.Branch(0x85, "replay-original"); // The consumer reads the full WORD state.
            code.Emit("66 83 7A 02 18");
            code.Branch(0x84, "replay-original"); // WORD [row + 4] excludes army requests.
            code.Emit("80 7A 04 18");
            code.Branch(0x84, "replay-original"); // Keep the CT BYTE subtype exclusion too.
            code.Emit("C6 42 2E 03");
            code.Label("replay-original");
            code.Emit("61 9D");
            code.Emit("66 89 42 FE 8A 1A"); // Replay both original reindex operations.
            code.Jump(checked((uint)(RequestRenumberHook + 6)));
            return code.Finish(RequestStateCodeLength);
        }

        private static byte[] CreateRequestQuantityCode(uint origin)
        {
            Code code = new Code(origin);
            code.Emit("9C 60");
            code.Emit("80 7E 02 02");
            code.Branch(0x85, "replay-original"); // Keep the shared hook scoped to event type 2.
            code.Emit("C7 44 24 1C 00 00 00 00"); // Replace saved EAX with zero.
            code.Emit("61 9D 51"); // Restore state and preserve the original PUSH ECX.
            code.Jump(checked((uint)(RequestQuantityHook + 5)));

            code.Label("replay-original");
            code.Emit("61 9D");
            code.Emit("0F BF 46 0C 51");
            code.Jump(checked((uint)(RequestQuantityHook + 5)));
            return code.Finish(RequestQuantityCodeLength);
        }

        private static void ValidateAllocation()
        {
            Allocation[] ordered = allocations.OrderBy(item => item.Start).ToArray();
            int end = RegionStart;
            foreach (Allocation allocation in ordered)
            {
                if (allocation.Start < RegionStart || allocation.End > RegionEnd || allocation.Start < end)
                    throw new InvalidOperationException("请求规则的 .ztw01 分配超出或重叠于 0x2400..0x2800。 ");
                end = allocation.End;
            }
        }

        private static byte[] Hex(string value)
        {
            return value.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(part => Byte.Parse(part, System.Globalization.NumberStyles.HexNumber)).ToArray();
        }

        private sealed class Allocation
        {
            internal readonly int Start;
            internal readonly int Length;
            internal int End { get { return checked(Start + Length); } }

            internal Allocation(int start, int length)
            {
                Start = start;
                Length = length;
            }
        }

        private sealed class Code
        {
            private readonly uint origin;
            private readonly List<byte> bytes = new List<byte>();
            private readonly Dictionary<string, int> labels = new Dictionary<string, int>(StringComparer.Ordinal);
            private readonly List<Tuple<int, byte, string>> branches = new List<Tuple<int, byte, string>>();
            private readonly List<Tuple<int, uint>> jumps = new List<Tuple<int, uint>>();

            internal Code(uint origin) { this.origin = origin; }

            internal void Emit(string value) { bytes.AddRange(Hex(value)); }
            internal void Emit(byte[] value) { bytes.AddRange(value); }
            internal void Dword(uint value) { bytes.AddRange(BitConverter.GetBytes(value)); }

            internal void Branch(byte condition, string target)
            {
                bytes.Add(0x0F);
                bytes.Add(condition);
                branches.Add(Tuple.Create(bytes.Count, condition, target));
                bytes.AddRange(new byte[4]);
            }

            internal void Jump(uint target)
            {
                bytes.Add(0xE9);
                jumps.Add(Tuple.Create(bytes.Count, target));
                bytes.AddRange(new byte[4]);
            }

            internal void Label(string name)
            {
                if (labels.ContainsKey(name)) throw new InvalidOperationException("请求规则机器码标签重复：" + name);
                labels.Add(name, bytes.Count);
            }

            internal byte[] Finish(int slotLength)
            {
                foreach (Tuple<int, byte, string> branch in branches)
                {
                    int target;
                    if (!labels.TryGetValue(branch.Item3, out target))
                        throw new InvalidOperationException("请求规则机器码标签不存在：" + branch.Item3);
                    PatchDword(branch.Item1, checked(target - (branch.Item1 + 4)));
                }
                foreach (Tuple<int, uint> jump in jumps)
                    PatchDword(jump.Item1, Relative(jump.Item1 + 4, jump.Item2));
                if (bytes.Count > slotLength) throw new InvalidOperationException("请求规则机器码超出登记槽。");
                return bytes.ToArray();
            }

            private int Relative(int nextOffset, uint target)
            {
                long displacement = (long)target - ((long)origin + nextOffset);
                if (displacement < Int32.MinValue || displacement > Int32.MaxValue)
                    throw new InvalidOperationException("请求规则机器码相对跳转超出范围。");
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
