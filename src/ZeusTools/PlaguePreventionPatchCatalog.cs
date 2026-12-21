using System;
using System.Collections.Generic;

namespace ZeusTweaker
{
    internal static class PlaguePreventionPatchCatalog
    {
        internal const string PlaguePreventionId = "city-no-plague";

        internal static bool IsCandidateId(string id)
        {
            return String.Equals(id, PlaguePreventionId, StringComparison.Ordinal);
        }

        internal static IEnumerable<ExecutablePatchDefinition> CreateDefinitions(GameVersionFamily family)
        {
            if (family != GameVersionFamily.EngGog && family != GameVersionFamily.ChineseCompact)
                throw new ArgumentOutOfRangeException("family");

            // Both registered families have these exact six-byte MOV entries.
            // The predicate returns AL=0. Outbreak callers own their argument
            // cleanup, so the shared entry must use RET, never RET 4.
            byte[] disabledOutbreak = { 0x31, 0xC0, 0xC3, 0x90, 0x90, 0x90 };
            byte[] predicateEntry = { 0x8B, 0x15, 0x70, 0x6A, 0xFE, 0x00 };
            byte[] outbreakEntry = { 0x8B, 0x0D, 0xF8, 0xEB, 0x91, 0x00 };
            return new[]
            {
                ExecutablePatchDefinition.CreateVariantComposite(PlaguePreventionId,
                    "不会爆发瘟疫", false, "enabled",
                    ExecutablePatchVariant.Create("original", "原版",
                        ExecutablePatchRange.Create(0x47FF0, predicateEntry, predicateEntry),
                        ExecutablePatchRange.Create(0x481B0, outbreakEntry, outbreakEntry)),
                    ExecutablePatchVariant.Create("enabled", "已开启",
                        ExecutablePatchRange.Create(0x47FF0, predicateEntry, disabledOutbreak),
                        ExecutablePatchRange.Create(0x481B0, outbreakEntry, disabledOutbreak)))
            };
        }
    }
}
