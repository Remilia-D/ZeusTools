using System;
using System.Collections.Generic;
using System.Linq;

namespace ZeusTweaker
{
    /// <summary>
    /// Original-location sacrifice patch and the bounded panhellenic competition variants.
    /// Candidate definitions remain gameplay-unvalidated until the live-entry probes and
    /// manual game checks are complete.
    /// </summary>
    internal static class SacrificeCompetitionPatchCatalog
    {
        internal const string FreeSacrificeId = "sanctuary-free-sacrifice";
        internal const string PanhellenicCompetitionId = "panhellenic-competition";

        internal const int CompetitionSlotStart = 0xA8;
        internal const int CompetitionSlotLength = 0x17;

        private const int SacrificeHook = 0xE980D;
        private const int SacrificeContinuation = 0xE9919;
        private const int ParticipationHook = 0x165999;
        private const int ParticipationContinuation = 0x1659A2;
        private const int WinHook = 0x165F92;
        private const int ParticipationSlotLength = 9;
        private const int WinHookLength = 2;

        private static readonly byte[] SacrificeOriginal = Hex(
            "80 7E 32 14 0F 83 02 01 00 00 55 E8 73 0B 00 00 8B F8 55 8D 04 FD 00 00 00 00");
        private static readonly byte[] ParticipationOriginal = Hex("84 C0 6A 00 B9 F0 73 91 00");
        private static readonly byte[] WinOriginal = Hex("7D 0B");

        internal static bool IsCandidateId(string id)
        {
            return id == FreeSacrificeId || id == PanhellenicCompetitionId;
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
            else
            {
                throw new ArgumentOutOfRangeException("family");
            }

            ExecutablePatchVariant freeSacrifice = FreeSacrificeVariant();
            return new[]
            {
                ExecutablePatchDefinition.CreateVariantComposite(
                    FreeSacrificeId, "圣所祭祀无需牲畜", false, "enabled",
                    ExecutablePatchVariant.Create("original", "原版",
                        ExecutablePatchRange.Create(SacrificeHook, SacrificeOriginal, SacrificeOriginal)),
                    freeSacrifice),
                ExecutablePatchDefinition.CreateVariantComposite(
                    PanhellenicCompetitionId, "泛希腊运动会", false, "participate",
                    CompetitionOriginalVariant(containerRaw),
                    CompetitionVariant("participate", "必定参赛", true, false, containerRva, containerRaw),
                    CompetitionVariant("win", "必定夺冠", true, true, containerRva, containerRaw))
            };
        }

        private static ExecutablePatchVariant FreeSacrificeVariant()
        {
            var patched = new List<byte>();
            // Preserve the original CMP flags while applying the free-stock floor.
            patched.AddRange(Hex("80 7E 32 14 9C 80 7E 32 18 73 04 C6 46 32 18 9D"));
            patched.AddRange(PeSectionService.NearJump(
                (uint)SacrificeHook + (uint)patched.Count, SacrificeContinuation));
            patched.AddRange(Enumerable.Repeat((byte)0x90, SacrificeOriginal.Length - patched.Count));
            return ExecutablePatchVariant.Create("enabled", "已开启",
                ExecutablePatchRange.Create(SacrificeHook, SacrificeOriginal, patched.ToArray()));
        }

        private static ExecutablePatchVariant CompetitionOriginalVariant(uint containerRaw)
        {
            return ExecutablePatchVariant.Create("original", "原版",
                ExecutablePatchRange.Create(ParticipationHook, ParticipationOriginal, ParticipationOriginal),
                ExecutablePatchRange.Create(WinHook, WinOriginal, WinOriginal),
                ExecutablePatchRange.Create(checked((int)containerRaw + CompetitionSlotStart),
                    new byte[CompetitionSlotLength], new byte[CompetitionSlotLength]));
        }

        private static ExecutablePatchVariant CompetitionVariant(string id, string displayName,
            bool participate, bool forceWin, uint containerRva, uint containerRaw)
        {
            var ranges = new List<ExecutablePatchRange>();
            byte[] participationPatched = ParticipationOriginal;
            byte[] slotOriginal = new byte[CompetitionSlotLength];
            byte[] slotPatched = slotOriginal;

            if (participate)
            {
                var helper = ParticipationHelper(containerRva);
                byte[] transfer = PeSectionService.NearJump(ParticipationHook,
                    containerRva + CompetitionSlotStart);
                participationPatched = transfer.Concat(Enumerable.Repeat((byte)0x90,
                    ParticipationOriginal.Length - transfer.Length)).ToArray();
                slotPatched = helper.Concat(Enumerable.Repeat((byte)0x90,
                    CompetitionSlotLength - helper.Length)).ToArray();
            }

            byte[] winPatched = forceWin ? Hex("90 90") : WinOriginal;
            ranges.Add(ExecutablePatchRange.Create(ParticipationHook, ParticipationOriginal, participationPatched));
            ranges.Add(ExecutablePatchRange.Create(WinHook, WinOriginal, winPatched));
            ranges.Add(ExecutablePatchRange.Create(checked((int)containerRaw + CompetitionSlotStart),
                slotOriginal, slotPatched));
            return ExecutablePatchVariant.Create(id, displayName, ranges.ToArray());
        }

        private static byte[] ParticipationHelper(uint containerRva)
        {
            var helper = new List<byte>
            {
                0x84, 0xC0,             // test al,al: the original getter's Boolean is AL.
                0x75, 0x02,             // jnz past the one-byte correction.
                0xB0, 0x01,             // mov al,1 when AL is false, regardless of EAX high bits.
                0x84, 0xC0,             // replay the original TEST AL flags for the continuation.
                0x6A, 0x00,             // replay push 0.
                0xB9, 0xF0, 0x73, 0x91, 0x00 // replay mov ecx,0x9173F0.
            };
            helper.AddRange(PeSectionService.NearJump(
                containerRva + CompetitionSlotStart + (uint)helper.Count,
                ParticipationContinuation));
            if (helper.Count > CompetitionSlotLength)
                throw new InvalidOperationException("泛希腊参赛helper超出登记的23字节区域。");
            return helper.ToArray();
        }

        private static byte[] Hex(string text)
        {
            return text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(value => Convert.ToByte(value, 16)).ToArray();
        }
    }
}
